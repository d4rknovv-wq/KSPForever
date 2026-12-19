//! Single-pass O(N) ConfigNode parser matching KSP's `PreFormatConfig` + `RecurseFormat`
//! semantics and encoding the result into a compact flat binary wire format.

pub const WIRE_MAGIC: u32 = 0x4B53_5043; // "KSPC"
pub const OP_ENTER_NODE: u8 = 1;
pub const OP_VALUE: u8 = 2;
pub const OP_EXIT_NODE: u8 = 3;

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
enum Token<'a> {
    OpenBrace,
    CloseBrace,
    Single(&'a str),
    Pair(&'a str, &'a str),
}

/// Splits a trimmed, brace-free segment at the first `=` exactly like `ConfigNode.CustomEqualSplit`.
#[inline]
fn split_kv(seg: &str) -> Token<'_> {
    match seg.find('=') {
        None => Token::Single(seg),
        Some(idx) => {
            let key = seg[..idx].trim();
            let val = seg[idx + 1..].trim();
            Token::Pair(key, val)
        }
    }
}

/// Tokenizes KSP config text into flat tokens matching `ConfigNode.PreFormatConfig`.
fn tokenize(text: &str) -> Vec<Token<'_>> {
    let text = text.strip_prefix('\u{FEFF}').unwrap_or(text);
    let est_tokens = (text.len() / 24).max(16);
    let mut tokens = Vec::with_capacity(est_tokens);

    // Split on `\n` or `\r` (matching `String.Split('\n', '\r')` and `File.ReadAllLines`).
    // Empty segments between `\r` and `\n` in `\r\n` are discarded by trim/empty check.
    for raw_line in text.split(['\n', '\r']) {
        let no_comment = match raw_line.find("//") {
            Some(0) => continue,
            Some(idx) => &raw_line[..idx],
            None => raw_line,
        };
        let line = no_comment.trim();
        if line.is_empty() {
            continue;
        }

        // Fast path: most lines in .cfg/.sfs have no braces at all.
        if !line.contains(['{', '}']) {
            tokens.push(split_kv(line));
            continue;
        }

        // Split at every `{` and `}`, trimming each segment and discarding empty ones.
        // This produces the exact same token sequence as KSP's backward `PreFormatConfig` pass.
        let mut start = 0;
        for (idx, ch) in line.char_indices() {
            if ch == '{' || ch == '}' {
                let before = line[start..idx].trim();
                if !before.is_empty() {
                    tokens.push(split_kv(before));
                }
                tokens.push(if ch == '{' {
                    Token::OpenBrace
                } else {
                    Token::CloseBrace
                });
                start = idx + 1;
            }
        }
        let tail = line[start..].trim();
        if !tail.is_empty() {
            tokens.push(split_kv(tail));
        }
    }

    tokens
}

struct WireBuilder {
    ops: Vec<u8>,
    strings: Vec<u8>,
    total_nodes: u32,
    total_values: u32,
}

impl WireBuilder {
    fn with_capacity(token_count: usize, input_len: usize) -> Self {
        let mut ops = Vec::with_capacity(16 + token_count * 12);
        ops.resize(16, 0);
        Self {
            ops,
            strings: Vec::with_capacity(input_len / 2),
            total_nodes: 0,
            total_values: 0,
        }
    }

    #[inline]
    fn push_str(&mut self, s: &str) -> (u32, u32) {
        let off = self.strings.len() as u32;
        let bytes = s.as_bytes();
        let len = bytes.len() as u32;
        self.strings.extend_from_slice(bytes);
        (off, len)
    }

    #[inline]
    fn enter_node(&mut self, name: &str) {
        let (off, len) = self.push_str(name);
        self.ops.push(OP_ENTER_NODE);
        self.ops.extend_from_slice(&off.to_le_bytes());
        self.ops.extend_from_slice(&len.to_le_bytes());
        self.total_nodes += 1;
    }

    #[inline]
    fn push_value(&mut self, key: &str, val: &str) {
        let (k_off, k_len) = self.push_str(key);
        let (v_off, v_len) = self.push_str(val);
        self.ops.push(OP_VALUE);
        self.ops.extend_from_slice(&k_off.to_le_bytes());
        self.ops.extend_from_slice(&k_len.to_le_bytes());
        self.ops.extend_from_slice(&v_off.to_le_bytes());
        self.ops.extend_from_slice(&v_len.to_le_bytes());
        self.total_values += 1;
    }

    #[inline]
    fn exit_node(&mut self) {
        self.ops.push(OP_EXIT_NODE);
    }

    fn finish(mut self) -> Option<Vec<u8>> {
        let op_len = u32::try_from(self.ops.len().checked_sub(16)?).ok()?;
        let _str_len = u32::try_from(self.strings.len()).ok()?;
        self.ops[0..4].copy_from_slice(&WIRE_MAGIC.to_le_bytes());
        self.ops[4..8].copy_from_slice(&op_len.to_le_bytes());
        self.ops[8..12].copy_from_slice(&self.total_nodes.to_le_bytes());
        self.ops[12..16].copy_from_slice(&self.total_values.to_le_bytes());
        self.ops.extend_from_slice(&self.strings);
        Some(self.ops)
    }
}

/// Parses KSP config text into the binary wire format.
///
/// Returns `None` when the token list is empty (matching `ConfigNode.LoadFromStringArray`
/// returning `null` for empty/comment-only files).
pub fn parse_confignode_to_wire(text: &str) -> Option<Vec<u8>> {
    let tokens = tokenize(text);
    if tokens.is_empty() {
        return None;
    }

    let mut builder = WireBuilder::with_capacity(tokens.len(), text.len());
    let mut i = 0;
    let mut depth: usize = 0;
    let len = tokens.len();

    while i < len {
        match tokens[i] {
            Token::Pair(k, v) => {
                builder.push_value(k, v);
                i += 1;
            }
            Token::OpenBrace => {
                builder.enter_node("");
                depth += 1;
                i += 1;
            }
            Token::CloseBrace => {
                if depth == 0 {
                    // `RecurseFormat` at root returns immediately on an unmatched `}`.
                    break;
                }
                builder.exit_node();
                depth -= 1;
                i += 1;
            }
            Token::Single(name) => {
                if i + 1 < len && tokens[i + 1] == Token::OpenBrace {
                    builder.enter_node(name);
                    depth += 1;
                    i += 2;
                } else {
                    // Stray single-token line without following `{`: ignored by `RecurseFormat`.
                    i += 1;
                }
            }
        }
    }

    builder.finish()
}

/// Parses raw file bytes (UTF-8 with lossy fallback, matching .NET `StreamReader`) into wire format.
pub fn parse_confignode_bytes(bytes: &[u8]) -> Option<Vec<u8>> {
    let text = String::from_utf8_lossy(bytes);
    parse_confignode_to_wire(&text)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[derive(Debug, PartialEq, Eq)]
    struct TestNode {
        name: String,
        values: Vec<(String, String)>,
        nodes: Vec<TestNode>,
    }

    fn decode_wire(wire: &[u8]) -> TestNode {
        assert!(wire.len() >= 16);
        let magic = u32::from_le_bytes(wire[0..4].try_into().expect("magic"));
        assert_eq!(magic, WIRE_MAGIC);
        let op_len = u32::from_le_bytes(wire[4..8].try_into().expect("op_len")) as usize;
        let ops = &wire[16..16 + op_len];
        let strings = &wire[16 + op_len..];

        let read_u32 = |pos: &mut usize| -> u32 {
            let v = u32::from_le_bytes(ops[*pos..*pos + 4].try_into().expect("u32"));
            *pos += 4;
            v
        };
        let read_str = |off: u32, len: u32| -> String {
            let s = &strings[off as usize..(off + len) as usize];
            std::str::from_utf8(s).expect("utf8").to_owned()
        };

        let mut stack = vec![TestNode {
            name: "root".to_owned(),
            values: Vec::new(),
            nodes: Vec::new(),
        }];

        let mut pos = 0;
        while pos < ops.len() {
            let op = ops[pos];
            pos += 1;
            match op {
                OP_ENTER_NODE => {
                    let off = read_u32(&mut pos);
                    let len = read_u32(&mut pos);
                    stack.push(TestNode {
                        name: read_str(off, len),
                        values: Vec::new(),
                        nodes: Vec::new(),
                    });
                }
                OP_VALUE => {
                    let ko = read_u32(&mut pos);
                    let kl = read_u32(&mut pos);
                    let vo = read_u32(&mut pos);
                    let vl = read_u32(&mut pos);
                    let top = stack.last_mut().expect("stack");
                    top.values.push((read_str(ko, kl), read_str(vo, vl)));
                }
                OP_EXIT_NODE => {
                    let finished = stack.pop().expect("pop");
                    stack.last_mut().expect("parent").nodes.push(finished);
                }
                other => panic!("unexpected op {other}"),
            }
        }
        while stack.len() > 1 {
            let finished = stack.pop().expect("pop");
            stack.last_mut().expect("parent").nodes.push(finished);
        }
        stack.pop().expect("root")
    }

    #[test]
    fn empty_and_comments_return_none() {
        assert!(parse_confignode_to_wire("").is_none());
        assert!(parse_confignode_to_wire("   \r\n  // comment\n\t\n").is_none());
    }

    #[test]
    fn parses_standard_ksp_cfg_with_inline_braces_and_comments() {
        let input = "\u{FEFF}// Header comment\r\nPART\r\n{\r\n  name = mk1pod // inline comment\r\n  MODULE { name = ModuleCommand }\r\n  emptyVal =\r\n  = emptyKey\r\n  multiEq = a = b = c\r\n  {\r\n    anon = Кириллица\r\n  }\r\n}\r\n";
        let wire = parse_confignode_to_wire(input).expect("non-empty");
        let root = decode_wire(&wire);

        assert_eq!(root.name, "root");
        assert_eq!(root.nodes.len(), 1);
        let part = &root.nodes[0];
        assert_eq!(part.name, "PART");
        assert_eq!(
            part.values,
            vec![
                ("name".into(), "mk1pod".into()),
                ("emptyVal".into(), "".into()),
                ("".into(), "emptyKey".into()),
                ("multiEq".into(), "a = b = c".into()),
            ]
        );
        assert_eq!(part.nodes.len(), 2);
        assert_eq!(part.nodes[0].name, "MODULE");
        assert_eq!(
            part.nodes[0].values,
            vec![("name".into(), "ModuleCommand".into())]
        );
        assert_eq!(part.nodes[1].name, "");
        assert_eq!(
            part.nodes[1].values,
            vec![("anon".into(), "Кириллица".into())]
        );
    }

    #[test]
    fn stray_tokens_and_unmatched_close_brace_match_ksp() {
        let input = "strayLine\nA\n{\n  x = 1\n}\n}\nB\n{\n  y = 2\n}\n";
        let wire = parse_confignode_to_wire(input).expect("non-empty");
        let root = decode_wire(&wire);
        assert_eq!(root.nodes.len(), 1);
        assert_eq!(root.nodes[0].name, "A");
    }
}
