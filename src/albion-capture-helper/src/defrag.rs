use std::collections::HashMap;
use std::time::{Duration, Instant};

const MAX_IPV4_PAYLOAD: usize = 65_535;
const MAX_PENDING_FRAGMENTS: usize = 256;
const FRAGMENT_TIMEOUT: Duration = Duration::from_secs(5);
const BITSET_WORDS: usize = (MAX_IPV4_PAYLOAD + 63) / 64;

#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash)]
struct FragmentKey {
    src_ip: [u8; 4],
    dst_ip: [u8; 4],
    identification: u16,
    protocol: u8,
}

struct FragmentBuffer {
    payload: Vec<u8>,
    received_bits: Box<[u64; BITSET_WORDS]>,
    received_count: usize,
    total_length: Option<usize>,
    last_seen: Instant,
}

impl FragmentBuffer {
    fn new(now: Instant) -> Self {
        Self {
            payload: vec![0u8; MAX_IPV4_PAYLOAD],
            received_bits: Box::new([0u64; BITSET_WORDS]),
            received_count: 0,
            total_length: None,
            last_seen: now,
        }
    }

    fn is_complete(&self, expected: usize) -> bool {
        if self.received_count < expected {
            return false;
        }
        let full_words = expected >> 6;
        for word in &self.received_bits[..full_words] {
            if *word != u64::MAX {
                return false;
            }
        }
        let rem = expected & 63;
        if rem > 0 {
            let mask = (1u64 << rem) - 1;
            if (self.received_bits[full_words] & mask) != mask {
                return false;
            }
        }
        true
    }

    fn insert(&mut self, offset: usize, data: &[u8], more_fragments: bool, now: Instant) -> Option<usize> {
        let end = offset.checked_add(data.len())?;
        if data.is_empty() || end > MAX_IPV4_PAYLOAD {
            return None;
        }
        if let Some(expected) = self.total_length {
            if end > expected {
                return None;
            }
        }
        self.last_seen = now;
        if !more_fragments {
            match self.total_length {
                Some(existing) if existing != end => return None,
                None => self.total_length = Some(end),
                Some(_) => {}
            }
        }
        self.payload[offset..end].copy_from_slice(data);
        for i in offset..end {
            let word = i >> 6;
            let mask = 1u64 << (i & 63);
            if (self.received_bits[word] & mask) == 0 {
                self.received_bits[word] |= mask;
                self.received_count += 1;
            }
        }
        if let Some(expected) = self.total_length {
            if self.is_complete(expected) {
                return Some(expected);
            }
        }
        None
    }
}

pub struct Ipv4Defragmenter {
    pending: HashMap<FragmentKey, FragmentBuffer>,
    last_prune: Instant,
}

impl Ipv4Defragmenter {
    pub fn new() -> Self {
        Self {
            pending: HashMap::new(),
            last_prune: Instant::now(),
        }
    }

    pub fn push_fragment(
        &mut self,
        src_ip: [u8; 4],
        dst_ip: [u8; 4],
        identification: u16,
        protocol: u8,
        fragment_offset: usize,
        more_fragments: bool,
        payload: &[u8],
        now: Instant,
    ) -> Option<Vec<u8>> {
        if payload.is_empty()
            || fragment_offset
                .checked_add(payload.len())
                .is_none_or(|end| end > MAX_IPV4_PAYLOAD)
        {
            return None;
        }

        if !self.pending.is_empty() && now.duration_since(self.last_prune) >= Duration::from_secs(1) {
            self.last_prune = now;
            self.pending
                .retain(|_, buf| now.duration_since(buf.last_seen) < FRAGMENT_TIMEOUT);
        }

        let key = FragmentKey {
            src_ip,
            dst_ip,
            identification,
            protocol,
        };

        if !self.pending.contains_key(&key) {
            if self.pending.len() >= MAX_PENDING_FRAGMENTS {
                if let Some((&oldest_key, _)) =
                    self.pending.iter().min_by_key(|(_, b)| b.last_seen)
                {
                    self.pending.remove(&oldest_key);
                }
            }
            self.pending.insert(key, FragmentBuffer::new(now));
        }

        let complete_len = {
            let buf = self.pending.get_mut(&key)?;
            buf.insert(fragment_offset, payload, more_fragments, now)
        };

        if let Some(expected_len) = complete_len {
            let mut buf = self.pending.remove(&key)?;
            buf.payload.truncate(expected_len);
            return Some(buf.payload);
        }

        None
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn reassembles_out_of_order_fragments() {
        let mut defrag = Ipv4Defragmenter::new();
        let now = Instant::now();
        let src = [5, 188, 125, 10];
        let dst = [10, 0, 0, 2];

        // Second fragment arrives first
        let part2 = b"WORLD!!!";
        assert!(defrag
            .push_fragment(src, dst, 42, 17, 8, false, part2, now)
            .is_none());

        // First fragment arrives second
        let part1 = b"HELLO___";
        let full = defrag
            .push_fragment(src, dst, 42, 17, 0, true, part1, now)
            .expect("should reassemble");
        assert_eq!(&full, b"HELLO___WORLD!!!");
    }

    #[test]
    fn rejects_hole_filled_premature_completion() {
        let mut defrag = Ipv4Defragmenter::new();
        let now = Instant::now();
        let src = [5, 188, 125, 10];
        let dst = [10, 0, 0, 2];

        // Fragment beyond expected end arrives first (offset 100..200, MF=1)
        let beyond = [0xAAu8; 100];
        assert!(defrag
            .push_fragment(src, dst, 99, 17, 100, true, &beyond, now)
            .is_none());

        // Final fragment (offset 80..100, MF=0) sets total_length=100; bytes 0..80 are still missing!
        let tail = [0xBBu8; 20];
        assert!(defrag
            .push_fragment(src, dst, 99, 17, 80, false, &tail, now)
            .is_none());
    }
}
