use chrono::Local;
use std::fs::{self, File};
use std::path::{Path, PathBuf};
use zip::write::SimpleFileOptions;
use zip::{ZipArchive, ZipWriter};

#[derive(Clone, Debug, PartialEq, Eq)]
pub struct SaveEntry {
    pub name: String,
    pub has_persistent: bool,
    pub file_count: usize,
}

#[derive(Clone, Debug, PartialEq, Eq)]
pub struct BackupEntry {
    pub file_name: String,
    pub size_bytes: u64,
    pub path: PathBuf,
}

pub fn scan_saves(ksp_root: &Path) -> Vec<SaveEntry> {
    let mut out = Vec::new();
    let saves_dir = ksp_root.join("saves");
    let Ok(rd) = fs::read_dir(saves_dir) else {
        return out;
    };
    for entry in rd.flatten() {
        let p = entry.path();
        if !p.is_dir() {
            continue;
        }
        let Some(name) = p.file_name().and_then(|s| s.to_str()) else {
            continue;
        };
        if name.eq_ignore_ascii_case("scenarios") || name.eq_ignore_ascii_case("training") {
            continue;
        }
        let has_persistent = p.join("persistent.sfs").exists();
        let file_count = count_files(&p);
        out.push(SaveEntry {
            name: name.to_string(),
            has_persistent,
            file_count,
        });
    }
    out.sort_by(|a, b| {
        a.name
            .to_ascii_lowercase()
            .cmp(&b.name.to_ascii_lowercase())
    });
    out
}

pub fn scan_backups(ksp_root: &Path) -> Vec<BackupEntry> {
    let mut out = Vec::new();
    let dir = ksp_root.join("kspforever_backups");
    let Ok(rd) = fs::read_dir(dir) else {
        return out;
    };
    for entry in rd.flatten() {
        let p = entry.path();
        if !p
            .extension()
            .and_then(|s| s.to_str())
            .is_some_and(|ext| ext.eq_ignore_ascii_case("zip"))
        {
            continue;
        }
        let size_bytes = entry.metadata().map(|m| m.len()).unwrap_or(0);
        let file_name = entry.file_name().to_string_lossy().to_string();
        out.push(BackupEntry {
            file_name,
            size_bytes,
            path: p,
        });
    }
    out.sort_by(|a, b| b.file_name.cmp(&a.file_name));
    out
}

pub fn create_save_backup(ksp_root: &Path, save_name: &str) -> std::io::Result<PathBuf> {
    let mut comps = Path::new(save_name).components();
    match (comps.next(), comps.next()) {
        (Some(std::path::Component::Normal(_)), None) => {}
        _ => {
            return Err(std::io::Error::new(
                std::io::ErrorKind::InvalidInput,
                format!("Invalid save name '{save_name}'"),
            ));
        }
    }
    let save_dir = ksp_root.join("saves").join(save_name);
    if !save_dir.is_dir() {
        return Err(std::io::Error::new(
            std::io::ErrorKind::NotFound,
            format!("Save '{save_name}' not found"),
        ));
    }
    let backup_dir = ksp_root.join("kspforever_backups");
    fs::create_dir_all(&backup_dir)?;

    let ts = Local::now().format("%Y%m%d_%H%M%S");
    let mut zip_path = backup_dir.join(format!("{save_name}_{ts}.zip"));
    let mut suffix = 1u32;
    while zip_path.exists() {
        zip_path = backup_dir.join(format!("{save_name}_{ts}_{suffix}.zip"));
        suffix += 1;
    }
    let tmp_path = zip_path.with_extension("zip.tmp");
    let write_res = (|| -> std::io::Result<()> {
        let file = File::create(&tmp_path)?;
        let mut zip = ZipWriter::new(file);
        let opts = SimpleFileOptions::default().compression_method(zip::CompressionMethod::Deflated);
        add_dir_to_zip(&mut zip, &save_dir, Path::new(save_name), opts)?;
        zip.finish().map_err(std::io::Error::other)?;
        Ok(())
    })();
    if let Err(err) = write_res {
        let _ = fs::remove_file(&tmp_path);
        return Err(err);
    }
    fs::rename(&tmp_path, &zip_path)?;
    Ok(zip_path)
}

pub fn restore_backup(ksp_root: &Path, zip_path: &Path) -> std::io::Result<()> {
    let file = File::open(zip_path)?;
    let mut archive = ZipArchive::new(file).map_err(std::io::Error::other)?;
    let saves_root = ksp_root.join("saves");
    fs::create_dir_all(&saves_root)?;

    for i in 0..archive.len() {
        let mut entry = archive.by_index(i).map_err(std::io::Error::other)?;
        let Some(rel) = entry.enclosed_name().map(|p| p.to_path_buf()) else {
            continue;
        };
        let out_path = saves_root.join(rel);
        if entry.is_dir() {
            fs::create_dir_all(&out_path)?;
        } else {
            if let Some(parent) = out_path.parent() {
                fs::create_dir_all(parent)?;
            }
            let mut out = File::create(&out_path)?;
            std::io::copy(&mut entry, &mut out)?;
        }
    }
    Ok(())
}

fn add_dir_to_zip(
    zip: &mut ZipWriter<File>,
    src_dir: &Path,
    prefix: &Path,
    opts: SimpleFileOptions,
) -> std::io::Result<()> {
    for entry in fs::read_dir(src_dir)?.flatten() {
        let p = entry.path();
        let rel = prefix.join(entry.file_name());
        let rel_str = rel.to_string_lossy().replace('\\', "/");
        if p.is_dir() {
            zip.add_directory(&rel_str, opts)
                .map_err(std::io::Error::other)?;
            add_dir_to_zip(zip, &p, &rel, opts)?;
        } else {
            zip.start_file(&rel_str, opts)
                .map_err(std::io::Error::other)?;
            let mut f = File::open(&p)?;
            std::io::copy(&mut f, zip)?;
        }
    }
    Ok(())
}

fn count_files(dir: &Path) -> usize {
    let mut n = 0;
    let Ok(rd) = fs::read_dir(dir) else {
        return 0;
    };
    for entry in rd.flatten() {
        let p = entry.path();
        if p.is_dir() {
            n += count_files(&p);
        } else {
            n += 1;
        }
    }
    n
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn backup_and_restore_roundtrip() {
        let dir = std::env::temp_dir().join("ksp_forever_saves_test");
        let _ = fs::remove_dir_all(&dir);
        let save = dir.join("saves").join("MyCareer");
        fs::create_dir_all(&save).unwrap();
        fs::write(save.join("persistent.sfs"), "GAME { Title = Test }").unwrap();

        let zip_path = create_save_backup(&dir, "MyCareer").unwrap();
        assert!(zip_path.exists());

        fs::write(save.join("persistent.sfs"), "CORRUPTED").unwrap();
        restore_backup(&dir, &zip_path).unwrap();

        let restored = fs::read_to_string(save.join("persistent.sfs")).unwrap();
        assert_eq!(restored, "GAME { Title = Test }");
        let _ = fs::remove_dir_all(&dir);
    }
}
