#![allow(dead_code, non_camel_case_types)]

use std::ffi::{c_void, CString};
use std::io;
use std::os::unix::io::RawFd;
use std::time::{SystemTime, UNIX_EPOCH};

pub const AF_PACKET: i32 = 17;
pub const SOCK_DGRAM: i32 = 2;
pub const SOCK_NONBLOCK: i32 = 0o4000;
pub const SOCK_CLOEXEC: i32 = 0o2000000;
pub const ETH_P_ALL: u16 = 0x0003;
pub const ETH_P_IP: u16 = 0x0800;
pub const ETH_P_IPV6: u16 = 0x86DD;

pub const SOL_SOCKET: i32 = 1;
pub const SO_RCVBUF: i32 = 8;
pub const SO_PEERCRED: i32 = 17;
pub const SO_ATTACH_FILTER: i32 = 26;

pub const POLLIN: i16 = 0x0001;
pub const POLLERR: i16 = 0x0008;
pub const POLLHUP: i16 = 0x0010;
pub const POLLNVAL: i16 = 0x0020;
pub const SO_ERROR: i32 = 4;
pub const EFD_NONBLOCK: i32 = 0o4000;
pub const EFD_CLOEXEC: i32 = 0o2000000;

pub const SIGINT: i32 = 2;
pub const SIGTERM: i32 = 15;
pub const SIGPIPE: i32 = 13;
pub const SIG_IGN: usize = 1;

#[repr(C)]
#[derive(Clone, Copy, Debug)]
pub struct SockFilter {
    pub code: u16,
    pub jt: u8,
    pub jf: u8,
    pub k: u32,
}

#[repr(C)]
pub struct SockFprog {
    pub len: u16,
    pub filter: *const SockFilter,
}

#[repr(C)]
#[derive(Clone, Copy)]
pub struct SockAddrLl {
    pub sll_family: u16,
    pub sll_protocol: u16,
    pub sll_ifindex: i32,
    pub sll_hatype: u16,
    pub sll_pkttype: u8,
    pub sll_halen: u8,
    pub sll_addr: [u8; 8],
}

#[repr(C)]
#[derive(Clone, Copy)]
pub struct UCred {
    pub pid: i32,
    pub uid: u32,
    pub gid: u32,
}

#[repr(C)]
#[derive(Clone, Copy)]
pub struct PollFd {
    pub fd: RawFd,
    pub events: i16,
    pub revents: i16,
}

extern "C" {
    pub fn socket(domain: i32, ty: i32, protocol: i32) -> RawFd;
    pub fn bind(sockfd: RawFd, addr: *const SockAddrLl, addrlen: u32) -> i32;
    pub fn recvfrom(
        sockfd: RawFd,
        buf: *mut u8,
        len: usize,
        flags: i32,
        src_addr: *mut SockAddrLl,
        addrlen: *mut u32,
    ) -> isize;
    pub fn setsockopt(
        sockfd: RawFd,
        level: i32,
        optname: i32,
        optval: *const u8,
        optlen: u32,
    ) -> i32;
    pub fn getsockopt(
        sockfd: RawFd,
        level: i32,
        optname: i32,
        optval: *mut u8,
        optlen: *mut u32,
    ) -> i32;
    pub fn poll(fds: *mut PollFd, nfds: usize, timeout: i32) -> i32;
    pub fn eventfd(initval: u32, flags: i32) -> RawFd;
    pub fn read(fd: RawFd, buf: *mut c_void, count: usize) -> isize;
    pub fn write(fd: RawFd, buf: *const c_void, count: usize) -> isize;
    pub fn close(fd: RawFd) -> i32;
    pub fn getuid() -> u32;
    pub fn geteuid() -> u32;
    pub fn if_nametoindex(ifname: *const i8) -> u32;
    pub fn signal(sig: i32, handler: usize) -> usize;
}

pub fn now_unix_ms() -> i64 {
    SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map(|d| d.as_millis() as i64)
        .unwrap_or(0)
}

pub fn get_peer_uid(fd: RawFd) -> io::Result<u32> {
    let mut cred = UCred {
        pid: 0,
        uid: u32::MAX,
        gid: u32::MAX,
    };
    let mut len = std::mem::size_of::<UCred>() as u32;
    let rc = unsafe {
        getsockopt(
            fd,
            SOL_SOCKET,
            SO_PEERCRED,
            (&mut cred as *mut UCred).cast::<u8>(),
            &mut len,
        )
    };
    if rc != 0 {
        return Err(io::Error::last_os_error());
    }
    Ok(cred.uid)
}

pub fn get_authorized_desktop_uid() -> u32 {
    let euid = unsafe { geteuid() };
    if euid == 0 {
        if let Ok(sudo_uid) = std::env::var("SUDO_UID") {
            if let Ok(parsed) = sudo_uid.trim().parse::<u32>() {
                return parsed;
            }
        }
    }
    euid
}

pub fn resolve_ifindex(device: &str) -> io::Result<i32> {
    let cstr = CString::new(device).map_err(|_| {
        io::Error::new(io::ErrorKind::InvalidInput, "interface name contains NUL byte")
    })?;
    let idx = unsafe { if_nametoindex(cstr.as_ptr()) };
    if idx == 0 {
        return Err(io::Error::new(
            io::ErrorKind::NotFound,
            format!("network interface '{device}' not found"),
        ));
    }
    Ok(idx as i32)
}

pub fn create_wakeup_eventfd() -> io::Result<RawFd> {
    let fd = unsafe { eventfd(0, EFD_NONBLOCK | EFD_CLOEXEC) };
    if fd < 0 {
        return Err(io::Error::last_os_error());
    }
    Ok(fd)
}

pub fn signal_eventfd(fd: RawFd) {
    let val: u64 = 1;
    unsafe {
        let _ = write(fd, (&val as *const u64).cast::<c_void>(), 8);
    }
}

pub fn drain_eventfd(fd: RawFd) {
    let mut val: u64 = 0;
    unsafe {
        let _ = read(fd, (&mut val as *mut u64).cast::<c_void>(), 8);
    }
}

pub fn ignore_sigpipe() {
    unsafe {
        let _ = signal(SIGPIPE, SIG_IGN);
    }
}
