// Phase 1 page checks (the real page, a stub host, a FAKE CLOCK): the words a message shows, the inbox transitions, the one-line drop notice, and the nudge rule.
// The fake clock replaces Date.now for the checks and is put back at the end. Prints PASS / FAIL lines and a total into <pre id="__report">.
(function () {
  const sleep = ms => new Promise(r => setTimeout(r, ms));
  const rep = document.createElement('pre'); rep.id = '__report'; rep.style.cssText = 'position:fixed;left:-9999px'; document.body.appendChild(rep);
  const out = []; let pass = 0, fail = 0;
  const check = (name, got, want) => { const ok = got === want; if (ok) pass++; else fail++; out.push((ok ? 'PASS ' : 'FAIL ') + name + (ok ? '' : ' (got ' + JSON.stringify(got) + ', want ' + JSON.stringify(want) + ')')); };
  (async function () {
    await sleep(2500);
    const H = window.__H; if (!H) { rep.textContent = 'NO SEAM'; return; }
    const realNow = Date.now; let fake = realNow();
    Date.now = () => fake;
    try {
      H.openChat('dm:Chief'); await sleep(300);
      const S = H.S;
      const iso = ms => new Date(ms).toISOString();
      const setStatus = (working, atMs, sinceMs) => { S.mirror.Chief = { entries: [], session: { exists: true }, loading: false, pending: [], status: { working, at: iso(atMs), since: sinceMs ? iso(sinceMs) : '' } }; };
      const mk = over => Object.assign({ k: 'p' + Math.random().toString(36).slice(2, 8), raw: 'hi', text: 'hi', at: fake, who: '', note: false, bot: 'Chief', state: 'queued', file: 'x.json', alive: false, sentAt: fake }, over);

      // ---- what a message shows (S1)
      setStatus(false, fake);
      check('queued, the bot is listening -> queued…', H.pendState(mk({ alive: true })), 'queued…');
      setStatus(true, fake, fake - 40000);
      check('queued, the bot is mid-step for 40 s -> busy with its current step (40 s)', H.pendState(mk({ alive: false })), 'busy with its current step (40 s)');
      setStatus(false, fake);
      check('queued, idle, no heartbeat at 10 s -> waking 0:10', H.pendState(mk({ sentAt: fake - 10000 })), 'waking 0:10');
      check('queued, idle, no heartbeat at 59 s -> waking 0:59', H.pendState(mk({ sentAt: fake - 59000 })), 'waking 0:59');
      check('queued, idle, no heartbeat at 61 s -> not listening for 60 s', H.pendState(mk({ sentAt: fake - 61000 })), 'not listening for 60 s');
      setStatus(true, fake - 30 * 60 * 1000, fake - 30 * 60 * 1000);
      check('a session whose last status is 30 min old is NOT busy (staleness guard) -> waking 0:10', H.pendState(mk({ sentAt: fake - 10000 })), 'waking 0:10');
      setStatus(false, fake);
      check('delivered -> delivered ✓', H.pendState(mk({ state: 'delivered' })), 'delivered ✓');
      check('delivered, not verified -> delivered (not verified) ✓', H.pendState(mk({ state: 'delivered', unverified: true })), 'delivered (not verified) ✓');
      check('dropped -> dropped: waited 10 min, nobody listening', H.pendState(mk({ state: 'dropped' })), 'dropped: waited 10 min, nobody listening');
      check('failed with a reason -> failed: file missing', H.pendState(mk({ state: 'failed', reason: 'file missing' })), 'failed: file missing');

      // ---- the inbox transitions (S2, S3)
      const mi = S.mirror.Chief;
      let p1 = mk({});
      mi.pending = [p1];
      H.inboxSettle('Chief', p1, { state: 'queued', alive: false });
      check('the host still has it queued: state queued, and seen queued', p1.state + '/' + !!p1.seenQueued, 'queued/true');
      H.inboxSettle('Chief', p1, { state: 'delivered' });
      check('the watcher moved it to done: queued -> delivered', p1.state, 'delivered');
      let p2 = mk({});
      H.inboxSettle('Chief', p2, { state: 'queued', alive: false });
      H.inboxSettle('Chief', p2, { state: 'missing' });
      check('missing after it was seen queued -> delivered (not verified)', p2.state + '/' + !!p2.unverified, 'delivered/true');
      let p3 = mk({});
      H.inboxSettle('Chief', p3, { state: 'missing' });
      check('missing and never seen queued -> failed: file missing', p3.state + ': ' + p3.reason, 'failed: file missing');
      let p4 = mk({ note: true });
      mi.pending = [p4];
      const before4 = H.notesDropped.Chief || 0;
      H.inboxSettle('Chief', p4, { state: 'dropped' });
      check('a stale note is counted, not kept in the list', mi.pending.indexOf(p4) < 0 && (H.notesDropped.Chief || 0) === before4 + 1, true);
      mi.pending = [];

      // ---- the drop notice: at most one line per 10 minutes (S3)
      fake += 11 * 60 * 1000;
      const chat = H.chatById('dm:Chief');
      const notices = () => (chat.messages || []).filter(m => m.kind === 'event' && /was dropped/.test(m.text || '')).length;
      const n0 = notices();
      H.noteDropped('Chief', chat); H.noteDropped('Chief', chat); H.noteDropped('Chief', chat);
      check('three drops in a row give one chat line', notices() - n0, 1);
      fake += 10 * 60 * 1000 + 1000;
      H.noteDropped('Chief', chat);
      check('a drop after 10 minutes gives the next line', notices() - n0, 2);

      // ---- the nudge rule (S5)
      check('every open item needs Storm -> skipped', H.nudgeSkipReason({}, [{ needs: true }, { needs: true }]), 'every open item needs Storm');
      check('one item needs Storm and one does not -> not skipped for that reason', H.nudgeSkipReason({}, [{ needs: true }, { needs: false }]), '');
      check('a nudge still in flight (no turn ended since) -> skipped', H.nudgeSkipReason({ nudgeOpen: true, turnsEnded: 3, turnsAtNudge: 3 }, [{ needs: false }]), 'one nudge is still in flight');
      check('a turn ended since the last nudge -> allowed', H.nudgeSkipReason({ nudgeOpen: true, turnsEnded: 4, turnsAtNudge: 3 }, [{ needs: false }]), '');
      const d = {}, open = [{ needs: false }];
      for (let i = 1; i <= 5; i++) { d.turnsEnded = (d.turnsEnded || 0) + 1; check('nudge ' + i + ' of the hour is allowed', H.nudgeSkipReason(d, open), ''); H.nudgeSent(d); }
      d.turnsEnded = (d.turnsEnded || 0) + 1;
      check('nudge 6 of the hour is allowed', H.nudgeSkipReason(d, open), ''); H.nudgeSent(d);
      d.turnsEnded = (d.turnsEnded || 0) + 1;
      check('nudge 7 in the same hour is skipped (six in the last hour)', H.nudgeSkipReason(d, open), 'six nudges in the last hour');
      fake += 61 * 60 * 1000;
      check('an hour later the window has rolled over (allowed again)', H.nudgeSkipReason(d, open), '');
    } catch (e) {
      out.push('EXCEPTION ' + (e && e.message || e)); fail++;
    } finally {
      Date.now = realNow;
      out.push('TOTAL ' + pass + ' passed, ' + fail + ' failed');
      out.push('ERRS: ' + ((window.__errs || []).slice(0, 5).join(' | ') || 'none'));
      rep.textContent = out.join('\n');
    }
  })();
})();
