//! Zero-dependency persistent worker thread pool for multi-core CPU batching.

use std::any::Any;
use std::panic::{self, AssertUnwindSafe};
use std::sync::atomic::{AtomicUsize, Ordering};
use std::sync::{Arc, Condvar, Mutex, OnceLock};
use std::thread;

struct PoolState {
    generation: usize,
    active_workers: usize,
    done_workers: usize,
    total: usize,
    chunk_size: usize,
    job_fn: usize,
    job_ctx: usize,
    panic_payload: Option<Box<dyn Any + Send>>,
}

struct SharedPool {
    dispatch_lock: Mutex<()>,
    state: Mutex<PoolState>,
    worker_cv: Condvar,
    done_cv: Condvar,
    next_idx: AtomicUsize,
    worker_count: AtomicUsize,
}

struct WorkerDoneGuard<'a> {
    pool: &'a SharedPool,
}

impl Drop for WorkerDoneGuard<'_> {
    fn drop(&mut self) {
        if let Ok(mut st) = self.pool.state.lock() {
            st.done_workers += 1;
            if st.done_workers >= st.active_workers {
                self.pool.done_cv.notify_one();
            }
        }
    }
}

struct CallerWaitGuard<'a> {
    pool: &'a SharedPool,
}

impl Drop for CallerWaitGuard<'_> {
    fn drop(&mut self) {
        if let Ok(mut st) = self.pool.state.lock() {
            while st.done_workers < st.active_workers {
                match self.pool.done_cv.wait(st) {
                    Ok(g) => st = g,
                    Err(e) => st = e.into_inner(),
                }
            }
            st.job_fn = 0;
            st.job_ctx = 0;
        }
    }
}

unsafe fn invoke_erased<F: Fn(usize, usize) + Sync>(ctx: usize, start: usize, end: usize) {
    // SAFETY: `ctx` is a valid pointer to `&F` for the duration of `parallel_chunks`.
    let f = unsafe { &*(ctx as *const F) };
    f(start, end);
}

static POOL: OnceLock<Arc<SharedPool>> = OnceLock::new();

fn global_pool() -> &'static Arc<SharedPool> {
    POOL.get_or_init(|| {
        let requested = thread::available_parallelism()
            .map(|n| n.get().saturating_sub(1).clamp(1, 6))
            .unwrap_or(1);

        let pool = Arc::new(SharedPool {
            dispatch_lock: Mutex::new(()),
            state: Mutex::new(PoolState {
                generation: 0,
                active_workers: 0,
                done_workers: 0,
                total: 0,
                chunk_size: 1,
                job_fn: 0,
                job_ctx: 0,
                panic_payload: None,
            }),
            worker_cv: Condvar::new(),
            done_cv: Condvar::new(),
            next_idx: AtomicUsize::new(0),
            worker_count: AtomicUsize::new(0),
        });

        let mut spawned = 0_usize;
        for _ in 0..requested {
            let worker_idx = spawned;
            let p = Arc::clone(&pool);
            if thread::Builder::new()
                .name(format!("ksp-rust-w{worker_idx}"))
                .spawn(move || worker_loop(&p, worker_idx))
                .is_ok()
            {
                spawned += 1;
            }
        }
        pool.worker_count.store(spawned, Ordering::Release);

        pool
    })
}

fn worker_loop(pool: &SharedPool, worker_idx: usize) {
    let mut seen_gen = 0_usize;
    loop {
        let (active_workers, total, chunk_size, job_fn_addr, job_ctx) = {
            let mut st = match pool.state.lock() {
                Ok(g) => g,
                Err(_) => return,
            };
            while st.generation == seen_gen {
                st = match pool.worker_cv.wait(st) {
                    Ok(g) => g,
                    Err(_) => return,
                };
            }
            seen_gen = st.generation;
            (
                st.active_workers,
                st.total,
                st.chunk_size,
                st.job_fn,
                st.job_ctx,
            )
        };

        if worker_idx < active_workers && job_fn_addr != 0 {
            let _done_guard = WorkerDoneGuard { pool };
            // SAFETY: `job_fn_addr` was constructed from `invoke_erased::<F>` with the same signature.
            let func: unsafe fn(usize, usize, usize) = unsafe { std::mem::transmute(job_fn_addr) };
            let res = panic::catch_unwind(AssertUnwindSafe(|| {
                run_chunks(pool, total, chunk_size, func, job_ctx);
            }));
            if let Err(payload) = res {
                if let Ok(mut st) = pool.state.lock() {
                    if st.panic_payload.is_none() {
                        st.panic_payload = Some(payload);
                    }
                }
            }
        }
    }
}

#[inline]
fn run_chunks(
    pool: &SharedPool,
    total: usize,
    chunk_size: usize,
    func: unsafe fn(usize, usize, usize),
    job_ctx: usize,
) {
    loop {
        let start = pool.next_idx.fetch_add(chunk_size, Ordering::Relaxed);
        if start >= total {
            break;
        }
        let end = start.saturating_add(chunk_size).min(total);
        // SAFETY: Disjoint index range `[start, end)` within `[0, total)` while caller awaits completion.
        unsafe { func(job_ctx, start, end) };
    }
}

/// Executes `f(start, end)` over disjoint ranges covering `0..total` across worker threads
/// when `total >= min_chunk * 2`, or inline on the caller thread for smaller counts.
pub fn parallel_chunks<F: Fn(usize, usize) + Sync>(total: usize, min_chunk: usize, f: F) {
    if total == 0 {
        return;
    }
    let chunk_size = min_chunk.max(1);
    if total < chunk_size.saturating_mul(2) {
        f(0, total);
        return;
    }

    let pool = global_pool();
    let worker_count = pool.worker_count.load(Ordering::Acquire);
    if worker_count == 0 {
        f(0, total);
        return;
    }

    let _dispatch_guard = match pool.dispatch_lock.lock() {
        Ok(g) => g,
        Err(_) => {
            f(0, total);
            return;
        }
    };

    let needed_threads = total.div_ceil(chunk_size);
    let active_workers = (needed_threads.saturating_sub(1)).min(worker_count);
    if active_workers == 0 {
        f(0, total);
        return;
    }

    let func_ptr: unsafe fn(usize, usize, usize) = invoke_erased::<F>;
    let ctx_addr = (&f as *const F) as usize;

    pool.next_idx.store(0, Ordering::Release);
    {
        let mut st = match pool.state.lock() {
            Ok(g) => g,
            Err(_) => {
                f(0, total);
                return;
            }
        };
        st.active_workers = active_workers;
        st.done_workers = 0;
        st.total = total;
        st.chunk_size = chunk_size;
        st.job_fn = func_ptr as usize;
        st.job_ctx = ctx_addr;
        st.panic_payload = None;
        st.generation = st.generation.wrapping_add(1);
        pool.worker_cv.notify_all();
    }

    let caller_res = {
        let _wait_guard = CallerWaitGuard { pool };
        panic::catch_unwind(AssertUnwindSafe(|| {
            run_chunks(pool, total, chunk_size, func_ptr, ctx_addr);
        }))
    };

    // Wait guard has already guaranteed all workers finished before we touch `f` or unwind.
    let worker_panic = pool
        .state
        .lock()
        .ok()
        .and_then(|mut st| st.panic_payload.take());

    if let Err(payload) = caller_res {
        panic::resume_unwind(payload);
    }
    if let Some(payload) = worker_panic {
        panic::resume_unwind(payload);
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::sync::atomic::AtomicU64;

    #[test]
    fn parallel_chunks_visits_all_indices_across_sizes() {
        for total in [0_usize, 1, 17, 128, 513, 2000] {
            let hits: Vec<AtomicU64> = (0..total).map(|_| AtomicU64::new(0)).collect();
            parallel_chunks(total, 32, |start, end| {
                for slot in &hits[start..end] {
                    slot.fetch_add(1, Ordering::Relaxed);
                }
            });
            for (idx, h) in hits.iter().enumerate() {
                assert_eq!(h.load(Ordering::Relaxed), 1, "total={total} idx={idx}");
            }
        }
    }

    #[test]
    fn parallel_chunks_propagates_panic_without_deadlock() {
        let res = panic::catch_unwind(|| {
            parallel_chunks(1024, 32, |start, _end| {
                if start >= 128 {
                    panic!("intentional worker test panic");
                }
            });
        });
        assert!(res.is_err());

        // Pool must remain fully usable afterwards.
        let sum = AtomicU64::new(0);
        parallel_chunks(256, 32, |start, end| {
            sum.fetch_add((end - start) as u64, Ordering::Relaxed);
        });
        assert_eq!(sum.load(Ordering::Relaxed), 256);
    }
}
