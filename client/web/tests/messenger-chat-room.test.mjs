import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const messengerPath = path.resolve(__dirname, '..', 'src', 'game', 'messenger.ts');

test('messenger.ts handles 0xCA ChatRoomConnectionInfo and 0xCB FriendInvitationResult packets and exposes senders', () => {
  const src = fs.readFileSync(messengerPath, 'utf8');
  assert.ok(src.includes('case 0xca: this.chatRoomConnectionInfo(bytes); break;'));
  assert.ok(src.includes('case 0xcb: this.friendInvitationResult(bytes); break;'));
  assert.ok(src.includes("this.connection.send('ClientToServer', 'ChatRoomCreateRequest', { FriendName: friendName });"));
  assert.ok(src.includes("this.connection.send('ClientToServer', 'ChatRoomInvitationRequest', {"));
  assert.ok(src.includes("kind: 'chatRoomCreated'"));
  assert.ok(src.includes("kind: 'chatRoomInviteResult'"));
});
