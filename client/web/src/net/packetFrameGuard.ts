// Fail-safe binary MU packet framing validator for C1/C2/C3/C4 headers and F5 extended
// sub-packets (zero dependencies, strict TypeScript).

export type MuPacketHeader = 0xc1 | 0xc2 | 0xc3 | 0xc4;

export type PacketFrameError =
  | 'empty'
  | 'unknown-header'
  | 'truncated-header'
  | 'invalid-length'
  | 'truncated-payload'
  | 'length-mismatch'
  | 'truncated-subcode';

export interface ParsedMuPacketFrame {
  header: MuPacketHeader;
  declaredLength: number;
  code: number;
  subCode: number | null;
  payload: Uint8Array;
}

export type PacketFrameParseResult =
  | { ok: true; frame: ParsedMuPacketFrame }
  | { ok: false; reason: PacketFrameError };

export interface SplitStreamResult {
  frames: ParsedMuPacketFrame[];
  droppedBytes: number;
  remainder: Uint8Array;
}

export function isExtendedHeader(header: number): boolean {
  return header === 0xc2 || header === 0xc4;
}

export function isValidMuHeader(header: number): header is MuPacketHeader {
  return header === 0xc1 || header === 0xc2 || header === 0xc3 || header === 0xc4;
}

export function parseMuPacketFrame(
  bytes: Uint8Array,
  options: { requireExactLength?: boolean } = {},
): PacketFrameParseResult {
  if (bytes.byteLength === 0) {
    return { ok: false, reason: 'empty' };
  }

  const header = bytes[0];
  if (!isValidMuHeader(header)) {
    return { ok: false, reason: 'unknown-header' };
  }

  const headerSize = isExtendedHeader(header) ? 4 : 3;
  if (bytes.byteLength < headerSize) {
    return { ok: false, reason: 'truncated-header' };
  }

  const declaredLength = isExtendedHeader(header) ? (bytes[1] << 8) | bytes[2] : bytes[1];
  if (declaredLength < headerSize) {
    return { ok: false, reason: 'invalid-length' };
  }

  if (declaredLength > bytes.byteLength) {
    return { ok: false, reason: 'truncated-payload' };
  }

  if (options.requireExactLength && declaredLength !== bytes.byteLength) {
    return { ok: false, reason: 'length-mismatch' };
  }

  const code = bytes[headerSize - 1];
  let subCode: number | null = null;
  let payloadStart = headerSize;

  // F5 extended sub-packets carry a mandatory 1-byte subcode immediately after the opcode.
  if (code === 0xf5) {
    if (declaredLength < headerSize + 1) {
      return { ok: false, reason: 'truncated-subcode' };
    }
    subCode = bytes[headerSize];
    payloadStart = headerSize + 1;
  }

  return {
    ok: true,
    frame: {
      header,
      declaredLength,
      code,
      subCode,
      payload: bytes.slice(payloadStart, declaredLength),
    },
  };
}

/**
 * Splits a stream buffer into complete MU packet frames, skipping invalid/zero-length bytes
 * without stalling or looping infinitely.
 */
export function splitPacketStream(buffer: Uint8Array): SplitStreamResult {
  const frames: ParsedMuPacketFrame[] = [];
  let offset = 0;
  let droppedBytes = 0;

  while (offset < buffer.byteLength) {
    const header = buffer[offset];
    if (!isValidMuHeader(header)) {
      offset += 1;
      droppedBytes += 1;
      continue;
    }

    const headerSize = isExtendedHeader(header) ? 4 : 3;
    const remaining = buffer.byteLength - offset;
    if (remaining < headerSize) {
      break;
    }

    const declaredLength = isExtendedHeader(header)
      ? (buffer[offset + 1] << 8) | buffer[offset + 2]
      : buffer[offset + 1];

    if (declaredLength < headerSize) {
      // Zero/underflow length: advance 1 byte to guarantee forward progress.
      offset += 1;
      droppedBytes += 1;
      continue;
    }

    if (declaredLength > remaining) {
      break;
    }

    const parsed = parseMuPacketFrame(buffer.subarray(offset, offset + declaredLength), {
      requireExactLength: true,
    });
    if (parsed.ok) {
      frames.push(parsed.frame);
    } else {
      droppedBytes += declaredLength;
    }
    offset += declaredLength;
  }

  return {
    frames,
    droppedBytes,
    remainder: buffer.slice(offset),
  };
}
