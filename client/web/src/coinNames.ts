/** The name players see for a coin of the server, the same in English and Vietnamese; a name without an entry (Zen) stays. */
const COIN_NAMES: Record<string, string> = { WCoinC: 'W Coin (C)', WCoinP: 'W Coin (P)', GoblinPoints: 'Goblin Points' };

export function coinName(type: string): string {
  return COIN_NAMES[type] ?? type;
}
