use std::io::{self, Read, Write};

pub const MAGIC: &[u8; 4] = b"SATP";

pub const MSG_STATUS: u8 = 0x01;
pub const MSG_PACKET: u8 = 0x02;
pub const MSG_CMD_RESULT: u8 = 0x03;
pub const MSG_STATS: u8 = 0x04;
pub const MSG_COMMAND: u8 = 0x10;

#[repr(u8)]
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum SessionStatus {
    Ready = 0,
    Connecting = 1,
    Capturing = 2,
    Stopped = 3,
    PermissionDenied = 4,
    Faulted = 5,
}

#[repr(u8)]
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum CommandKind {
    StartCapture = 1,
    StopCapture = 2,
}

#[repr(u8)]
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum CommandStatus {
    Succeeded = 0,
    Rejected = 1,
    Failed = 2,
}

#[derive(Clone, Debug, PartialEq, Eq)]
pub struct IncomingCommand {
    pub command_id: [u8; 16],
    pub kind: CommandKind,
}

pub fn encode_status(status: SessionStatus, message: &str) -> Vec<u8> {
    let msg_bytes = message.as_bytes();
    let payload_len = 1 + msg_bytes.len();
    let mut buf = Vec::with_capacity(5 + payload_len);
    buf.push(MSG_STATUS);
    buf.extend_from_slice(&(payload_len as u32).to_le_bytes());
    buf.push(status as u8);
    buf.extend_from_slice(msg_bytes);
    buf
}

pub fn encode_packet(
    unix_ms: i64,
    ip_ver: u8,
    src_ipv4: [u8; 4],
    src_port: u16,
    dst_port: u16,
    udp_payload: &[u8],
) -> Vec<u8> {
    let payload_len = 8 + 1 + 4 + 2 + 2 + udp_payload.len();
    let mut buf = Vec::with_capacity(5 + payload_len);
    buf.push(MSG_PACKET);
    buf.extend_from_slice(&(payload_len as u32).to_le_bytes());
    buf.extend_from_slice(&unix_ms.to_le_bytes());
    buf.push(ip_ver);
    buf.extend_from_slice(&src_ipv4);
    buf.extend_from_slice(&src_port.to_le_bytes());
    buf.extend_from_slice(&dst_port.to_le_bytes());
    buf.extend_from_slice(udp_payload);
    buf
}

pub fn encode_command_result(
    command_id: [u8; 16],
    status: CommandStatus,
    message: &str,
) -> Vec<u8> {
    let msg_bytes = message.as_bytes();
    let payload_len = 16 + 1 + msg_bytes.len();
    let mut buf = Vec::with_capacity(5 + payload_len);
    buf.push(MSG_CMD_RESULT);
    buf.extend_from_slice(&(payload_len as u32).to_le_bytes());
    buf.extend_from_slice(&command_id);
    buf.push(status as u8);
    buf.extend_from_slice(msg_bytes);
    buf
}

pub fn encode_stats(packets: u64, udp_packets: u64, photon_candidates: u64) -> Vec<u8> {
    let mut buf = Vec::with_capacity(5 + 24);
    buf.push(MSG_STATS);
    buf.extend_from_slice(&24u32.to_le_bytes());
    buf.extend_from_slice(&packets.to_le_bytes());
    buf.extend_from_slice(&udp_packets.to_le_bytes());
    buf.extend_from_slice(&photon_candidates.to_le_bytes());
    buf
}

pub fn read_command<R: Read>(reader: &mut R) -> io::Result<Option<IncomingCommand>> {
    let mut header = [0u8; 5];
    match reader.read_exact(&mut header) {
        Ok(()) => {}
        Err(e) if e.kind() == io::ErrorKind::UnexpectedEof => return Ok(None),
        Err(e) => return Err(e),
    }

    let msg_type = header[0];
    let payload_len = u32::from_le_bytes([header[1], header[2], header[3], header[4]]) as usize;
    if msg_type != MSG_COMMAND || payload_len != 17 {
        return Err(io::Error::new(
            io::ErrorKind::InvalidData,
            format!("unexpected client frame type={msg_type} len={payload_len}"),
        ));
    }

    let mut payload = [0u8; 17];
    reader.read_exact(&mut payload)?;
    let mut command_id = [0u8; 16];
    command_id.copy_from_slice(&payload[..16]);
    let kind = match payload[16] {
        1 => CommandKind::StartCapture,
        2 => CommandKind::StopCapture,
        other => {
            return Err(io::Error::new(
                io::ErrorKind::InvalidData,
                format!("unsupported command kind {other}"),
            ))
        }
    };
    Ok(Some(IncomingCommand { command_id, kind }))
}

pub fn write_all_frame<W: Write>(writer: &mut W, frame: &[u8]) -> io::Result<()> {
    writer.write_all(frame)?;
    writer.flush()
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn encodes_packet_and_status_frames_accurately() {
        let status = encode_status(SessionStatus::Capturing, "ok");
        assert_eq!(status[0], MSG_STATUS);
        assert_eq!(u32::from_le_bytes(status[1..5].try_into().unwrap()), 3);
        assert_eq!(status[5], SessionStatus::Capturing as u8);
        assert_eq!(&status[6..], b"ok");

        let pkt = encode_packet(123456789, 4, [5, 188, 125, 15], 5056, 40123, &[0xF1, 0x01, 0x02]);
        assert_eq!(pkt[0], MSG_PACKET);
        assert_eq!(u32::from_le_bytes(pkt[1..5].try_into().unwrap()), 20);
        assert_eq!(i64::from_le_bytes(pkt[5..13].try_into().unwrap()), 123456789);
        assert_eq!(pkt[13], 4);
        assert_eq!(&pkt[14..18], &[5, 188, 125, 15]);
        assert_eq!(u16::from_le_bytes(pkt[18..20].try_into().unwrap()), 5056);
        assert_eq!(u16::from_le_bytes(pkt[20..22].try_into().unwrap()), 40123);
        assert_eq!(&pkt[22..], &[0xF1, 0x01, 0x02]);
    }

    #[test]
    fn reads_client_command_frame() {
        let mut raw = vec![MSG_COMMAND];
        raw.extend_from_slice(&17u32.to_le_bytes());
        let id = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16];
        raw.extend_from_slice(&id);
        raw.push(CommandKind::StartCapture as u8);
        let mut cursor = io::Cursor::new(raw);
        let cmd = read_command(&mut cursor).unwrap().unwrap();
        assert_eq!(cmd.command_id, id);
        assert_eq!(cmd.kind, CommandKind::StartCapture);
    }
}
