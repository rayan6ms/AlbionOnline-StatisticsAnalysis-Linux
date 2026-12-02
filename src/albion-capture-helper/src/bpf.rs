use crate::sys::{setsockopt, SockFilter, SockFprog, SO_ATTACH_FILTER, SOL_SOCKET};
use std::io;
use std::os::unix::io::RawFd;

// Classic BPF opcodes (Linux uapi/linux/filter.h)
const BPF_LD: u16 = 0x00;
const BPF_LDX: u16 = 0x01;
const BPF_JMP: u16 = 0x05;
const BPF_RET: u16 = 0x06;

const BPF_H: u16 = 0x08;
const BPF_B: u16 = 0x10;

const BPF_ABS: u16 = 0x20;
const BPF_IND: u16 = 0x40;
const BPF_MSH: u16 = 0xa0;

const BPF_JEQ: u16 = 0x10;
const BPF_JSET: u16 = 0x40;
const BPF_K: u16 = 0x00;

// Linux ancillary offset for skb->protocol (SKF_AD_OFF + SKF_AD_PROTOCOL)
const SKF_AD_PROTOCOL: u32 = 0xffff_f000;

const PROTO_IPV4: u32 = 0x0800;
const PROTO_IPV6: u32 = 0x86DD;
const IPPROTO_UDP: u32 = 17;

pub const ALBION_PORTS: [u16; 4] = [5055, 5056, 5058, 4535];

const fn stmt(code: u16, k: u32) -> SockFilter {
    SockFilter {
        code,
        jt: 0,
        jf: 0,
        k,
    }
}

const fn jump(code: u16, k: u32, jt: u8, jf: u8) -> SockFilter {
    SockFilter { code, jt, jf, k }
}

/// Exact 33-instruction filter including all 4 Albion ports (5055, 5056, 5058, 4535)
/// for both IPv4 and IPv6 plus IPv4 UDP fragments.
pub fn build_filter() -> [SockFilter; 33] {
    // Index 31 = ACCEPT, Index 32 = DROP
    // Jump target = (current_index + 1) + offset
    [
        // 0: A = skb->protocol
        stmt(BPF_LD | BPF_H | BPF_ABS, SKF_AD_PROTOCOL),
        // 1: if A == ETH_P_IP -> 2 else -> 17 (1+1+15 = 17)
        jump(BPF_JMP | BPF_JEQ | BPF_K, PROTO_IPV4, 0, 15),
        // --- IPv4 (2..=16) ---
        // 2: A = ip[9]
        stmt(BPF_LD | BPF_B | BPF_ABS, 9),
        // 3: if A == 17 -> 4 else -> 32 (3+1+28 = 32)
        jump(BPF_JMP | BPF_JEQ | BPF_K, IPPROTO_UDP, 0, 28),
        // 4: A = ip[6..8]
        stmt(BPF_LD | BPF_H | BPF_ABS, 6),
        // 5: if (A & 0x3fff) != 0 -> 31 (5+1+25 = 31) else -> 6
        jump(BPF_JMP | BPF_JSET | BPF_K, 0x3fff, 25, 0),
        // 6: X = 4 * (ip[0] & 0x0f)
        stmt(BPF_LDX | BPF_B | BPF_MSH, 0),
        // 7: A = udp.src (X+0)
        stmt(BPF_LD | BPF_H | BPF_IND, 0),
        // 8: if 5055 -> 31 (8+1+22 = 31)
        jump(BPF_JMP | BPF_JEQ | BPF_K, 5055, 22, 0),
        // 9: if 5056 -> 31 (9+1+21 = 31)
        jump(BPF_JMP | BPF_JEQ | BPF_K, 5056, 21, 0),
        // 10: if 5058 -> 31 (10+1+20 = 31)
        jump(BPF_JMP | BPF_JEQ | BPF_K, 5058, 20, 0),
        // 11: if 4535 -> 31 (11+1+19 = 31)
        jump(BPF_JMP | BPF_JEQ | BPF_K, 4535, 19, 0),
        // 12: A = udp.dst (X+2)
        stmt(BPF_LD | BPF_H | BPF_IND, 2),
        // 13: if 5055 -> 31 (13+1+17 = 31)
        jump(BPF_JMP | BPF_JEQ | BPF_K, 5055, 17, 0),
        // 14: if 5056 -> 31 (14+1+16 = 31)
        jump(BPF_JMP | BPF_JEQ | BPF_K, 5056, 16, 0),
        // 15: if 5058 -> 31 (15+1+15 = 31)
        jump(BPF_JMP | BPF_JEQ | BPF_K, 5058, 15, 0),
        // 16: if 4535 -> 31 (16+1+14 = 31) else -> 32 (16+1+15 = 32)
        jump(BPF_JMP | BPF_JEQ | BPF_K, 4535, 14, 15),
        // --- IPv6 (17..=30) ---
        // 17: if A == ETH_P_IPV6 -> 18 else -> 32 (17+1+14 = 32)
        jump(BPF_JMP | BPF_JEQ | BPF_K, PROTO_IPV6, 0, 14),
        // 18: A = ip6[6]
        stmt(BPF_LD | BPF_B | BPF_ABS, 6),
        // 19: if A == 17 -> 20 else -> 32 (19+1+12 = 32)
        jump(BPF_JMP | BPF_JEQ | BPF_K, IPPROTO_UDP, 0, 12),
        // 20: A = udp.src (offset 40)
        stmt(BPF_LD | BPF_H | BPF_ABS, 40),
        // 21: if 5055 -> 31 (21+1+9 = 31)
        jump(BPF_JMP | BPF_JEQ | BPF_K, 5055, 9, 0),
        // 22: if 5056 -> 31 (22+1+8 = 31)
        jump(BPF_JMP | BPF_JEQ | BPF_K, 5056, 8, 0),
        // 23: if 5058 -> 31 (23+1+7 = 31)
        jump(BPF_JMP | BPF_JEQ | BPF_K, 5058, 7, 0),
        // 24: if 4535 -> 31 (24+1+6 = 31)
        jump(BPF_JMP | BPF_JEQ | BPF_K, 4535, 6, 0),
        // 25: A = udp.dst (offset 42)
        stmt(BPF_LD | BPF_H | BPF_ABS, 42),
        // 26: if 5055 -> 31 (26+1+4 = 31)
        jump(BPF_JMP | BPF_JEQ | BPF_K, 5055, 4, 0),
        // 27: if 5056 -> 31 (27+1+3 = 31)
        jump(BPF_JMP | BPF_JEQ | BPF_K, 5056, 3, 0),
        // 28: if 5058 -> 31 (28+1+2 = 31)
        jump(BPF_JMP | BPF_JEQ | BPF_K, 5058, 2, 0),
        // 29: if 4535 -> 31 (29+1+1 = 31) else -> 32 (29+1+2 = 32)
        jump(BPF_JMP | BPF_JEQ | BPF_K, 4535, 1, 2),
        // 30: unreachable padding -> DROP
        stmt(BPF_RET | BPF_K, 0),
        // 31: ACCEPT
        stmt(BPF_RET | BPF_K, 0x0000_ffff),
        // 32: DROP
        stmt(BPF_RET | BPF_K, 0),
    ]
}

pub fn attach_albion_filter(fd: RawFd) -> io::Result<()> {
    let filter = build_filter();
    let prog = SockFprog {
        len: filter.len() as u16,
        filter: filter.as_ptr(),
    };
    let rc = unsafe {
        setsockopt(
            fd,
            SOL_SOCKET,
            SO_ATTACH_FILTER,
            (&prog as *const SockFprog).cast::<u8>(),
            std::mem::size_of::<SockFprog>() as u32,
        )
    };
    if rc != 0 {
        return Err(io::Error::last_os_error());
    }
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;

    fn eval_bpf(filter: &[SockFilter], proto: u16, pkt: &[u8]) -> u32 {
        let mut pc = 0usize;
        let mut a = 0u32;
        let mut x = 0u32;
        loop {
            let ins = filter[pc];
            let class = ins.code & 0x07;
            match class {
                BPF_LD => {
                    let size = ins.code & 0x18;
                    let mode = ins.code & 0xe0;
                    if mode == BPF_ABS && ins.k == SKF_AD_PROTOCOL {
                        a = proto as u32;
                    } else {
                        let off = match mode {
                            BPF_ABS => ins.k as usize,
                            BPF_IND => x as usize + ins.k as usize,
                            _ => panic!("unsupported LD mode"),
                        };
                        a = match size {
                            BPF_B => {
                                if off >= pkt.len() { return 0; }
                                pkt[off] as u32
                            }
                            BPF_H => {
                                if off + 2 > pkt.len() { return 0; }
                                u16::from_be_bytes([pkt[off], pkt[off + 1]]) as u32
                            }
                            _ => panic!("unsupported LD size"),
                        };
                    }
                    pc += 1;
                }
                BPF_LDX => {
                    assert_eq!(ins.code, BPF_LDX | BPF_B | BPF_MSH);
                    let off = ins.k as usize;
                    if off >= pkt.len() { return 0; }
                    x = ((pkt[off] & 0x0f) as u32) * 4;
                    pc += 1;
                }
                BPF_JMP => {
                    let op = ins.code & 0xf0;
                    let cond = match op {
                        BPF_JEQ => a == ins.k,
                        BPF_JSET => (a & ins.k) != 0,
                        _ => panic!("unsupported JMP op"),
                    };
                    pc += 1 + if cond { ins.jt as usize } else { ins.jf as usize };
                }
                BPF_RET => return ins.k,
                _ => panic!("unsupported BPF class"),
            }
        }
    }

    #[test]
    fn accepts_ipv4_albion_udp_and_rejects_other_ports_and_tcp() {
        let f = build_filter();
        let mut pkt = vec![0u8; 28];
        pkt[0] = 0x45;
        pkt[9] = 17;
        pkt[20..22].copy_from_slice(&5056u16.to_be_bytes());
        pkt[22..24].copy_from_slice(&40000u16.to_be_bytes());
        assert_ne!(eval_bpf(&f, 0x0800, &pkt), 0);

        // dst port 4535
        pkt[20..22].copy_from_slice(&40000u16.to_be_bytes());
        pkt[22..24].copy_from_slice(&4535u16.to_be_bytes());
        assert_ne!(eval_bpf(&f, 0x0800, &pkt), 0);

        // unrelated UDP port 443 -> drop
        pkt[22..24].copy_from_slice(&443u16.to_be_bytes());
        assert_eq!(eval_bpf(&f, 0x0800, &pkt), 0);

        // IPv4 UDP fragment -> accept
        pkt[6..8].copy_from_slice(&0x2000u16.to_be_bytes()); // MF=1
        assert_ne!(eval_bpf(&f, 0x0800, &pkt), 0);

        // IPv4 TCP fragment -> drop
        pkt[9] = 6;
        assert_eq!(eval_bpf(&f, 0x0800, &pkt), 0);
    }

    #[test]
    fn accepts_ipv6_albion_udp_and_rejects_non_albion() {
        let f = build_filter();
        let mut pkt = vec![0u8; 48];
        pkt[0] = 0x60;
        pkt[6] = 17;
        pkt[40..42].copy_from_slice(&5058u16.to_be_bytes());
        pkt[42..44].copy_from_slice(&50000u16.to_be_bytes());
        assert_ne!(eval_bpf(&f, 0x86DD, &pkt), 0);

        pkt[40..42].copy_from_slice(&12345u16.to_be_bytes());
        pkt[42..44].copy_from_slice(&5055u16.to_be_bytes());
        assert_ne!(eval_bpf(&f, 0x86DD, &pkt), 0);

        pkt[42..44].copy_from_slice(&80u16.to_be_bytes());
        assert_eq!(eval_bpf(&f, 0x86DD, &pkt), 0);

        // Non-IP protocol -> drop
        assert_eq!(eval_bpf(&f, 0x0806, &pkt), 0);
    }
}
