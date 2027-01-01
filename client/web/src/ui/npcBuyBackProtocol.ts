// Pure packet codec for HNMO NPC Buy-Back (0xF5 0x7B request -> C2 F5 7C JSON state).

export interface NpcBuyBackEntryView {
  entryId: string;
  npcNumber: number;
  itemGroup: number;
  itemNumber: number;
  itemName: string;
  level: number;
  hasSkill: boolean;
  isExcellent: boolean;
  isAncient: boolean;
  buyBackZenCost: number;
  expiresInSeconds: number;
}

export interface NpcBuyBackState {
  enabled: boolean;
  status?: string;
  messageEn?: string | null;
  messageVi?: string | null;
  entries: NpcBuyBackEntryView[];
}

const GROUP_KEY = 0xf5;
const REQUEST_SUBCODE = 0x7b;
const RESPONSE_SUBCODE = 0x7c;

const encoder = new TextEncoder();
const decoder = new TextDecoder();

export function encodeNpcBuyBackPacket(payload: { action: 'list' | 'buyback'; entryId?: string }): Uint8Array {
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

export function decodeNpcBuyBackPacket(bytes: Uint8Array): NpcBuyBackState | null {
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
    const parsed = JSON.parse(decoder.decode(bytes.subarray(5, end))) as Partial<NpcBuyBackState>;
    if (!parsed || typeof parsed.enabled !== 'boolean') {
      return null;
    }
    return {
      enabled: parsed.enabled,
      status: typeof parsed.status === 'string' ? parsed.status : undefined,
      messageEn: typeof parsed.messageEn === 'string' ? parsed.messageEn : null,
      messageVi: typeof parsed.messageVi === 'string' ? parsed.messageVi : null,
      entries: Array.isArray(parsed.entries) ? parsed.entries : [],
    };
  } catch {
    return null;
  }
}
