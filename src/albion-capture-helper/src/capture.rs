use crate::bpf::{attach_albion_filter, ALBION_PORTS};
use crate::defrag::Ipv4Defragmenter;
use crate::protocol::{encode_packet, encode_stats, SessionStatus};
use crate::sys::{
    bind, close, create_wakeup_eventfd, drain_eventfd, getsockopt, now_unix_ms, poll, recvfrom,
    resolve_ifindex, setsockopt, signal_eventfd, socket, PollFd, SockAddrLl, AF_PACKET,
    ETH_P_ALL, ETH_P_IP, ETH_P_IPV6, POLLERR, POLLHUP, POLLIN, POLLNVAL, SOCK_CLOEXEC,
    SOCK_DGRAM, SOCK_NONBLOCK, SOL_SOCKET, SO_ERROR, SO_RCVBUF,
};
use std::io;
use std::os::unix::io::RawFd;
use std::sync::atomic::{AtomicBool, AtomicU64, Ordering};
use std::sync::Arc;
use std::thread::{self, JoinHandle};
use std::time::{Duration, Instant};

const CAPTURE_RCVBUF_BYTES: i32 = 4 * 1024 * 1024;
const IPPROTO_UDP: u8 = 17;

pub struct CaptureCounters {
    pub packets: AtomicU64,
    pub udp_packets: AtomicU64,
    pub photon_candidates: AtomicU64,
}

impl CaptureCounters {
    pub fn new() -> Self {
        Self {
            packets: AtomicU64::new(0),
            udp_packets: AtomicU64::new(0),
            photon_candidates: AtomicU64::new(0),
        }
    }

    pub fn snapshot(&self) -> (u64, u64, u64) {
        (
            self.packets.load(Ordering::Relaxed),
            self.udp_packets.load(Ordering::Relaxed),
            self.photon_candidates.load(Ordering::Relaxed),
        )
    }
}

pub struct CaptureHandle {
    stop_flag: Arc<AtomicBool>,
    wakeup_fd: RawFd,
    thread: Option<JoinHandle<()>>,
}

impl CaptureHandle {
    pub fn is_finished(&self) -> bool {
        self.thread
            .as_ref()
            .map(|handle| handle.is_finished())
            .unwrap_or(true)
    }

    pub fn stop(mut self) {
        self.stop_flag.store(true, Ordering::SeqCst);
        signal_eventfd(self.wakeup_fd);
        if let Some(handle) = self.thread.take() {
            let _ = handle.join();
        }
        if self.wakeup_fd >= 0 {
            unsafe {
                close(self.wakeup_fd);
            }
            self.wakeup_fd = -1;
        }
    }
}

impl Drop for CaptureHandle {
    fn drop(&mut self) {
        self.stop_flag.store(true, Ordering::SeqCst);
        signal_eventfd(self.wakeup_fd);
        if let Some(handle) = self.thread.take() {
            let _ = handle.join();
        }
        if self.wakeup_fd >= 0 {
            unsafe {
                close(self.wakeup_fd);
            }
            self.wakeup_fd = -1;
        }
    }
}

pub fn open_packet_socket(device: Option<&str>, attach_filter: bool) -> io::Result<RawFd> {
    let proto_be = ETH_P_ALL.to_be();
    let fd = unsafe { socket(AF_PACKET, SOCK_DGRAM | SOCK_NONBLOCK | SOCK_CLOEXEC, proto_be as i32) };
    if fd < 0 {
        return Err(io::Error::last_os_error());
    }

    // Best-effort 4 MB kernel receive buffer.
    let rcvbuf = CAPTURE_RCVBUF_BYTES;
    unsafe {
        let _ = setsockopt(
            fd,
            SOL_SOCKET,
            SO_RCVBUF,
            (&rcvbuf as *const i32).cast::<u8>(),
            std::mem::size_of::<i32>() as u32,
        );
    }

    if attach_filter {
        if let Err(err) = attach_albion_filter(fd) {
            unsafe {
                close(fd);
            }
            return Err(err);
        }
    }

    let ifindex = match device {
        Some(name) if !name.is_empty() && !name.eq_ignore_ascii_case("any") => {
            match resolve_ifindex(name) {
                Ok(idx) => idx,
                Err(err) => {
                    unsafe {
                        close(fd);
                    }
                    return Err(err);
                }
            }
        }
        _ => 0,
    };

    let addr = SockAddrLl {
        sll_family: AF_PACKET as u16,
        sll_protocol: proto_be,
        sll_ifindex: ifindex,
        sll_hatype: 0,
        sll_pkttype: 0,
        sll_halen: 0,
        sll_addr: [0u8; 8],
    };

    let rc = unsafe { bind(fd, &addr, std::mem::size_of::<SockAddrLl>() as u32) };
    if rc != 0 {
        let err = io::Error::last_os_error();
        unsafe {
            close(fd);
        }
        return Err(err);
    }

    Ok(fd)
}

pub fn is_permission_error(err: &io::Error) -> bool {
    matches!(err.raw_os_error(), Some(1 | 13)) || err.kind() == io::ErrorKind::PermissionDenied
}

pub fn capture_device_label(device: Option<&str>) -> String {
    device
        .filter(|s| !s.is_empty())
        .unwrap_or("any")
        .to_string()
}

pub fn spawn_capture<F, S>(
    device: Option<String>,
    attach_filter: bool,
    counters: Arc<CaptureCounters>,
    on_frame: F,
    on_status: S,
) -> io::Result<CaptureHandle>
where
    F: Fn(Vec<u8>) + Send + 'static,
    S: Fn(SessionStatus, String) + Send + 'static,
{
    let sock_fd = open_packet_socket(device.as_deref(), attach_filter)?;
    let wakeup_fd = match create_wakeup_eventfd() {
        Ok(fd) => fd,
        Err(err) => {
            unsafe {
                close(sock_fd);
            }
            return Err(err);
        }
    };

    let stop_flag = Arc::new(AtomicBool::new(false));
    let stop_clone = Arc::clone(&stop_flag);

    let thread = match thread::Builder::new()
        .name("albion-capture".to_string())
        .spawn(move || {
            let mut buf = vec![0u8; 65_536];
            let mut defrag = Ipv4Defragmenter::new();
            let mut last_stats_emit = Instant::now();
            let mut last_emitted_counts = (0u64, 0u64, 0u64);
            let mut faulted = false;

            let mut poll_fds = [
                PollFd {
                    fd: sock_fd,
                    events: POLLIN,
                    revents: 0,
                },
                PollFd {
                    fd: wakeup_fd,
                    events: POLLIN,
                    revents: 0,
                },
            ];

            while !stop_clone.load(Ordering::Relaxed) {
                poll_fds[0].revents = 0;
                poll_fds[1].revents = 0;

                let rc = unsafe { poll(poll_fds.as_mut_ptr(), poll_fds.len(), 250) };
                if rc < 0 {
                    let err = io::Error::last_os_error();
                    if err.kind() == io::ErrorKind::Interrupted {
                        continue;
                    }
                    faulted = true;
                    on_status(SessionStatus::Faulted, format!("Capture poll failed: {err}"));
                    break;
                }

                if (poll_fds[1].revents & POLLIN) != 0 {
                    drain_eventfd(wakeup_fd);
                    if stop_clone.load(Ordering::Relaxed) {
                        break;
                    }
                }

                if (poll_fds[0].revents & (POLLERR | POLLHUP | POLLNVAL)) != 0
                    && (poll_fds[0].revents & POLLIN) == 0
                {
                    let mut so_err: i32 = 0;
                    let mut so_err_len = std::mem::size_of::<i32>() as u32;
                    let rc_err = unsafe {
                        getsockopt(
                            sock_fd,
                            SOL_SOCKET,
                            SO_ERROR,
                            (&mut so_err as *mut i32).cast::<u8>(),
                            &mut so_err_len,
                        )
                    };
                    let detail = if rc_err == 0 && so_err != 0 {
                        io::Error::from_raw_os_error(so_err).to_string()
                    } else {
                        format!("socket poll revents=0x{:x}", poll_fds[0].revents)
                    };
                    faulted = true;
                    on_status(
                        SessionStatus::Faulted,
                        format!("Capture interface error: {detail}"),
                    );
                    stop_clone.store(true, Ordering::SeqCst);
                    break;
                }

                if (poll_fds[0].revents & POLLIN) != 0 {
                    loop {
                        let mut sll = SockAddrLl {
                            sll_family: 0,
                            sll_protocol: 0,
                            sll_ifindex: 0,
                            sll_hatype: 0,
                            sll_pkttype: 0,
                            sll_halen: 0,
                            sll_addr: [0u8; 8],
                        };
                        let mut sll_len = std::mem::size_of::<SockAddrLl>() as u32;
                        let n = unsafe {
                            recvfrom(
                                sock_fd,
                                buf.as_mut_ptr(),
                                buf.len(),
                                0,
                                &mut sll,
                                &mut sll_len,
                            )
                        };
                        if n < 0 {
                            let err = io::Error::last_os_error();
                            if err.kind() == io::ErrorKind::WouldBlock {
                                break;
                            }
                            if err.kind() == io::ErrorKind::Interrupted {
                                continue;
                            }
                            faulted = true;
                            on_status(SessionStatus::Faulted, format!("Capture recv failed: {err}"));
                            stop_clone.store(true, Ordering::SeqCst);
                            break;
                        }
                        if n == 0 {
                            break;
                        }

                        counters.packets.fetch_add(1, Ordering::Relaxed);
                        let proto = u16::from_be(sll.sll_protocol);
                        let pkt = &buf[..n as usize];
                        if let Some(frame) =
                            extract_photon_udp_frame(proto, pkt, &mut defrag, &counters)
                        {
                            on_frame(frame);
                        }
                    }
                }

                if last_stats_emit.elapsed() >= Duration::from_secs(1) {
                    last_stats_emit = Instant::now();
                    let snap = counters.snapshot();
                    if snap != last_emitted_counts {
                        last_emitted_counts = snap;
                        on_frame(encode_stats(snap.0, snap.1, snap.2));
                    }
                }
            }

            let snap = counters.snapshot();
            if snap != last_emitted_counts {
                on_frame(encode_stats(snap.0, snap.1, snap.2));
            }
            unsafe {
                close(sock_fd);
            }
            if !faulted {
                on_status(SessionStatus::Stopped, "Capture stopped.".to_string());
            }
        }) {
        Ok(t) => t,
        Err(err) => {
            unsafe {
                close(sock_fd);
                close(wakeup_fd);
            }
            return Err(err);
        }
    };

    Ok(CaptureHandle {
        stop_flag,
        wakeup_fd,
        thread: Some(thread),
    })
}

fn is_photon_udp(src_port: u16, dst_port: u16, payload: &[u8]) -> bool {
    if payload.is_empty() {
        return false;
    }
    if ALBION_PORTS.contains(&src_port) || ALBION_PORTS.contains(&dst_port) {
        return true;
    }
    matches!(payload[0], 0xF1 | 0xF2 | 0xFE)
}

fn parse_udp_datagram(datagram: &[u8]) -> Option<(u16, u16, &[u8])> {
    if datagram.len() < 8 {
        return None;
    }
    let src_port = u16::from_be_bytes([datagram[0], datagram[1]]);
    let dst_port = u16::from_be_bytes([datagram[2], datagram[3]]);
    let udp_len = u16::from_be_bytes([datagram[4], datagram[5]]) as usize;
    if udp_len < 8 || datagram.len() < udp_len {
        return None;
    }
    let payload = &datagram[8..udp_len];
    Some((src_port, dst_port, payload))
}

pub fn extract_photon_udp_frame(
    proto: u16,
    ip_packet: &[u8],
    defrag: &mut Ipv4Defragmenter,
    counters: &CaptureCounters,
) -> Option<Vec<u8>> {
    match proto {
        ETH_P_IP => {
            if ip_packet.len() < 20 || (ip_packet[0] >> 4) != 4 {
                return None;
            }
            let ihl = ((ip_packet[0] & 0x0F) as usize) * 4;
            if ihl < 20 || ip_packet.len() < ihl || ip_packet[9] != IPPROTO_UDP {
                return None;
            }
            let total_len = u16::from_be_bytes([ip_packet[2], ip_packet[3]]) as usize;
            if total_len <= ihl || total_len > ip_packet.len() {
                return None;
            }
            let ip_end = total_len;

            let src_ip = [ip_packet[12], ip_packet[13], ip_packet[14], ip_packet[15]];
            let dst_ip = [ip_packet[16], ip_packet[17], ip_packet[18], ip_packet[19]];
            let flags_frag = u16::from_be_bytes([ip_packet[6], ip_packet[7]]);
            let more_fragments = (flags_frag & 0x2000) != 0;
            let frag_offset = ((flags_frag & 0x1FFF) as usize) * 8;

            if more_fragments || frag_offset != 0 {
                let ident = u16::from_be_bytes([ip_packet[4], ip_packet[5]]);
                let reassembled = defrag.push_fragment(
                    src_ip,
                    dst_ip,
                    ident,
                    ip_packet[9],
                    frag_offset,
                    more_fragments,
                    &ip_packet[ihl..ip_end],
                    Instant::now(),
                )?;
                let (src_port, dst_port, payload) = parse_udp_datagram(&reassembled)?;
                counters.udp_packets.fetch_add(1, Ordering::Relaxed);
                if !is_photon_udp(src_port, dst_port, payload) {
                    return None;
                }
                counters.photon_candidates.fetch_add(1, Ordering::Relaxed);
                return Some(encode_packet(
                    now_unix_ms(),
                    4,
                    src_ip,
                    src_port,
                    dst_port,
                    payload,
                ));
            }

            let (src_port, dst_port, payload) = parse_udp_datagram(&ip_packet[ihl..ip_end])?;
            counters.udp_packets.fetch_add(1, Ordering::Relaxed);
            if !is_photon_udp(src_port, dst_port, payload) {
                return None;
            }
            counters.photon_candidates.fetch_add(1, Ordering::Relaxed);
            Some(encode_packet(
                now_unix_ms(),
                4,
                src_ip,
                src_port,
                dst_port,
                payload,
            ))
        }
        ETH_P_IPV6 => {
            if ip_packet.len() < 40 || (ip_packet[0] >> 4) != 6 {
                return None;
            }
            let mut next_hdr = ip_packet[6];
            let mut offset = 40usize;
            while matches!(next_hdr, 0 | 43 | 60) {
                if ip_packet.len() < offset + 2 {
                    return None;
                }
                let ext_len = (ip_packet[offset + 1] as usize + 1) * 8;
                next_hdr = ip_packet[offset];
                offset = offset.checked_add(ext_len)?;
            }
            if next_hdr != IPPROTO_UDP || ip_packet.len() < offset + 8 {
                return None;
            }
            let (src_port, dst_port, payload) = parse_udp_datagram(&ip_packet[offset..])?;
            counters.udp_packets.fetch_add(1, Ordering::Relaxed);
            counters.photon_candidates.fetch_add(1, Ordering::Relaxed);
            Some(encode_packet(
                now_unix_ms(),
                6,
                [0, 0, 0, 0],
                src_port,
                dst_port,
                payload,
            ))
        }
        _ => None,
    }
}

pub fn list_network_devices() -> Vec<String> {
    let mut devices = vec!["any".to_string()];
    if let Ok(entries) = std::fs::read_dir("/sys/class/net") {
        let mut names: Vec<String> = entries
            .filter_map(|e| e.ok())
            .filter_map(|e| e.file_name().into_string().ok())
            .collect();
        names.sort();
        devices.extend(names);
    }
    devices
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::protocol::MSG_PACKET;

    #[test]
    fn extracts_ipv4_udp_photon_payload() {
        let mut pkt = vec![0u8; 32];
        pkt[0] = 0x45;
        pkt[2..4].copy_from_slice(&32u16.to_be_bytes());
        pkt[9] = IPPROTO_UDP;
        pkt[12..16].copy_from_slice(&[5, 188, 125, 42]);
        pkt[16..20].copy_from_slice(&[192, 168, 1, 2]);
        pkt[20..22].copy_from_slice(&5056u16.to_be_bytes());
        pkt[22..24].copy_from_slice(&44444u16.to_be_bytes());
        pkt[24..26].copy_from_slice(&12u16.to_be_bytes());
        pkt[28..32].copy_from_slice(&[0x01, 0x02, 0x03, 0x04]);

        let mut defrag = Ipv4Defragmenter::new();
        let counters = CaptureCounters::new();
        let frame = extract_photon_udp_frame(ETH_P_IP, &pkt, &mut defrag, &counters)
            .expect("expected photon frame");
        assert_eq!(frame[0], MSG_PACKET);
        assert_eq!(&frame[14..18], &[5, 188, 125, 42]);
        assert_eq!(&frame[22..], &[0x01, 0x02, 0x03, 0x04]);
    }
}
