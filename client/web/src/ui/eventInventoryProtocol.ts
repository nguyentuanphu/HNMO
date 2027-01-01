// Pure packet codec for HNMO 32-slot Event Inventory (F5 7D request -> C2 F5 7E JSON state).

export interface EventInventoryEntryView {
  entryId: string;
  slot: number;
  group: number;
  number: number;
  itemName: string;
  level: number;
  durability: number;
  source: string;
}

export interface EventInventoryState {
  enabled: boolean;
  capacity: number;
  status?: string;
  messageEn?: string | null;
  messageVi?: string | null;
  entries: EventInventoryEntryView[];
}

export type EventInventoryRequest =
  | { action: 'list' }
  | { action: 'deposit'; mainBagSlot: number; slot?: number }
  | { action: 'withdraw'; entryId: string };

const GROUP_KEY = 0xf5;
const REQUEST_SUBCODE = 0x7d;
const RESPONSE_SUBCODE = 0x7e;

const encoder = new TextEncoder();
const decoder = new TextDecoder();

export function encodeEventInventoryPacket(payload: EventInventoryRequest): Uint8Array {
  const jsonBytes = encoder.encode(JSON.stringify(payload));
  const totalLength = 5 + jsonBytes.length;
  const buffer = new Uint8Array(totalLength);
  buffer[0] = 0xc2;
  buffer[1] = (totalLength >> 8) & 0xff;
  buffer[2] = totalLength & 0xff;
  buffer[3] = GROUP_KEY;
  buffer[4] = REQUEST_SUBCODE;
  buffer.set(jsonBytes, 5);
  return buffer;
}

export function decodeEventInventoryPacket(bytes: Uint8Array): EventInventoryState | null {
  if (bytes.length < 5 || bytes[0] !== 0xc2 || bytes[3] !== GROUP_KEY || bytes[4] !== RESPONSE_SUBCODE) {
    return null;
  }
  let end = bytes.length;
  while (end > 5 && bytes[end - 1] === 0) {
    end -= 1;
  }
  if (end <= 5) {
    return null;
  }
  try {
    const parsed = JSON.parse(decoder.decode(bytes.subarray(5, end))) as Partial<EventInventoryState>;
    if (!parsed || typeof parsed.enabled !== 'boolean') {
      return null;
    }
    return {
      enabled: parsed.enabled,
      capacity: typeof parsed.capacity === 'number' && parsed.capacity > 0 ? parsed.capacity : 32,
      status: typeof parsed.status === 'string' ? parsed.status : undefined,
      messageEn: typeof parsed.messageEn === 'string' ? parsed.messageEn : null,
      messageVi: typeof parsed.messageVi === 'string' ? parsed.messageVi : null,
      entries: Array.isArray(parsed.entries) ? parsed.entries : [],
    };
  } catch {
    return null;
  }
}
