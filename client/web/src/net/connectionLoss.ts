// What a player is told about a lost connection, and which refusals of the way back are worth another try. English
// here; the language files translate the texts where they show (i18n.ts).

import { LOGIN_ALREADY_CONNECTED, LOGIN_CONNECTION_ERROR, LOGIN_INVALID_PASSWORD, LOGIN_SERVER_FULL, LoginRefusedError } from './session.js';

export const LOSS_TEXTS = {
  lost: 'The connection to the server was lost.',
  noAnswer: 'The server does not answer right now.',
  unreachable: 'The server cannot be reached right now.',
  disconnected: 'You are disconnected from the server.',
  full: 'The server is full.',
  signedIn: 'This account is still signed in.',
  signedInElsewhere: 'Is the game open on another device?',
  tryAgain: 'Try again',
  /** Leads to the server choice (short: it has to fit the game's button). */
  servers: 'Servers',
} as const;

export interface Refusal {
  /** The reason may pass by itself: the tries go on. */
  again: boolean;
  /** What to tell the player ('' : nothing special). */
  note: string;
}

/** What a failed try to come back means. */
export function refusalOf(error: unknown): Refusal {
  if (!(error instanceof LoginRefusedError)) return { again: true, note: '' };
  if (error.hasNotice) return { again: false, note: error.message };
  switch (error.code) {
    case LOGIN_SERVER_FULL: return { again: true, note: LOSS_TEXTS.full };
    // The server may still hold the lost session for a moment.
    case LOGIN_ALREADY_CONNECTED: return { again: true, note: LOSS_TEXTS.signedIn };
    // A spent or expired ticket: the next try takes a new one.
    case LOGIN_INVALID_PASSWORD:
    case LOGIN_CONNECTION_ERROR: return { again: true, note: '' };
    default: return { again: false, note: error.message };
  }
}

/** The lines of the box once the automatic tries ended; `note` is why the last one failed. */
export function gaveUpLines(note: string): string[] {
  if (note === LOSS_TEXTS.signedIn) return [LOSS_TEXTS.signedIn, LOSS_TEXTS.signedInElsewhere];
  return [LOSS_TEXTS.lost, note || LOSS_TEXTS.noAnswer];
}
