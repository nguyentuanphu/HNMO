// Who may announce the guild for the siege: the server counts the level together with the master level
// (CastleSiegeRegisterGuildAction), so a master after a reset may do it too.
import assert from 'node:assert/strict';
import { test } from 'node:test';

import { CastleSiege } from '../public/js/game/castleSiege.js';

test('the master level counts for the siege registration', () => {
  assert.equal(CastleSiege.canDeclare(true, 199), false);
  assert.equal(CastleSiege.canDeclare(true, 200), true);
  assert.equal(CastleSiege.canDeclare(true, 1, 199), true);
  assert.equal(CastleSiege.canDeclare(true, 1, 198), false);
  assert.equal(CastleSiege.canDeclare(false, 400, 200), false);
});
