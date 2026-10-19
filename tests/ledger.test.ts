/**
 * Accounting conservation: every dollar the company's cash moves is in some site's books (revenue, running costs,
 * fees and wages, penalties, or a purchase or reward in the ledger), checked once a sim second by the multi-day
 * suite's meter (scripts/lib/peakMeter.ts). Here on a two-site career saved by 1.10.0 (Southfield and Riverside,
 * day 6), where the company's cash is handed from site to site within each tick.
 */
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { gunzipSync } from 'node:zlib';
import { Network } from '../src/game/simulation/Network';
import { restoreSave } from '../src/game/save/saveSystem';
import { createCommands } from '../src/game/simulation/commands';
import { Meter } from '../scripts/lib/peakMeter';

const TEXT = gunzipSync(readFileSync(new URL('./fixtures/saves/v1.10.0-two-sites.json.gz', import.meta.url))).toString('utf8');

test("with two sites, every dollar of the company's cash over three game hours is in one site's books, purchases and rewards included", () => {
  const res = restoreSave(JSON.parse(TEXT))!;
  const net = new Network([res.state, ...res.others], res.selectedSite);
  const sims = () => net.order().map((id) => net.sites.get(id)!);
  const m = new Meter();
  let bought = false;
  for (let i = 0; i < 3 * 360 * 30; i++) {
    net.tick();
    if (i % 60 === 0) net.drainEffects();
    for (const x of sims()) for (const ev of x.state.events) if (!ev.resolved) ev.expiresAt = x.state.time;
    // a purchase at the second site an hour in, as the HUD makes it (the command, then the cash shared)
    if (!bought && i === 360 * 30) {
      const riverside = net.sites.get('riverside')!;
      const r = createCommands(riverside).purchaseUpgrade('buyForklift');
      bought = r.ok;
      net.spread(riverside.state);
    }
    if (i % 30 === 0) m.second(net.active, sims());
  }
  assert.ok(bought, 'a forklift was bought at Riverside');
  assert.equal(m.economyCount, 0, m.economyExamples.join('\n'));
  assert.equal(m.invariantCount, 0, m.invariants.join('\n'));
  // and the check does catch money from nowhere
  net.active.state.economy.cash += 100;
  net.spread(net.active.state);
  m.second(net.active, sims());
  assert.equal(m.economyCount, 1, 'unbooked cash is found');
});
