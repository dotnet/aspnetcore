# Review Concerns - Analysis and Fixes

## Concern 1: Connection loss blocking reconnection indefinitely

**Issue**: If `pauseCircuit(signal)` is waiting on a deferral that settles when its signal is aborted, connection loss can block reconnection indefinitely. `runPauseDeferrals` does not register `_activePauseDeferral` for an external signal, so the `onclose` handler cannot release the pause that `reconnect()` awaits.

**Root Cause**: 
- `runPauseDeferrals()` only stores `_activePauseDeferral` for internal (non-external) signals
- When connection closes, `abortPauseDeferrals()` is called, but it has no effect on external signals
- `reconnect()` awaits `_pausingPromise` which may be waiting on an external signal that never aborts

**Fix**:
1. Added `_pauseDeferralSignal` field to track the active signal (internal or external)
2. `runPauseDeferrals()` now stores the signal in `_pauseDeferralSignal` regardless of whether it's external or internal
3. `abortPauseDeferrals()` now clears `_pauseDeferralSignal` when aborting
4. For external signals with internal controllers, we chain the abort by listening to the external signal's abort event
5. `reconnect()` checks if `_pauseDeferralSignal` is aborted and returns false early to prevent indefinite waiting

**Code Changes**:
- Added `_pauseDeferralSignal` field (line ~87)
- Updated `runPauseDeferrals()` to track and coordinate signal abort (lines ~437-468)
- Updated `abortPauseDeferrals()` to clear `_pauseDeferralSignal` (line ~403)
- Updated `reconnect()` to check if deferral signal is aborted (line ~312)

---

## Concern 2: Test bypasses pauseCore() stub

**Issue**: Calling `pauseCore()` directly bypasses the `pause()` stub in the test. The existing test "client/auto pause fires every registered deferral before pausing" uses an unstarted manager, so the real core returns false and its final ordering assertion fails.

**Root Cause**:
- `pauseCircuit()` calls `pauseCore()`, not `pause()`
- Server-initiated pause calls `pause()` after deferrals
- The test only stubbed `pause()`, missing the `pauseCore()` path
- Both paths need to be intercepted for complete test coverage

**Fix**:
1. Added `pauseCore?` to the `InternalServerPause` interface as an optional method
2. Updated `beforeEach()` to stub both `pause()` and `pauseCore()` with the same implementation
3. Both server-initiated and client-initiated pause paths now report 'pause' to the order array

**Code Changes**:
- Updated `InternalServerPause` interface to include optional `pauseCore?` (line ~8)
- Updated `beforeEach()` stub setup to intercept `pauseCore()` (lines ~24-30)

---

## Concern 3: Race between reconnect() and resume()

**Issue**: After a successful pause, queued `reconnect()` and `resume()` calls can race because resume does not join `_reconnectingPromise` when `_pauseUnconfirmed` is false. A late reconnect can overwrite `_connection` or detach the renderer after `ResumeCircuit` succeeds, leaving recovery unusable.

**Root Cause**:
- `resume()` doesn't wait for in-flight `reconnect()` calls
- If `reconnect()` starts after `ResumeCircuit` succeeds, it can:
  - Overwrite `_connection` with a new connection
  - Detach/reattach the renderer, disrupting state
  - Leave the resumed circuit in an unusable state

**Fix**:
1. `resume()` now joins `_reconnectingPromise` before proceeding with resume logic
2. This applies regardless of `_pauseUnconfirmed` state to cover all reconnect scenarios
3. Added try-catch to ignore reconnect errors since resume will handle connection setup independently
4. Added detailed logging to show reconnect is being awaited

**Code Changes**:
- Updated `resume()` to join any in-flight reconnect (lines ~591-598)
- Added safeguard check at reconnect entry point (lines ~312-314)

---

## Concern 4: Overlapping pause calls inherit wrong cancellation

**Issue**: When a signal-controlled pause is waiting on a deferral, a concurrent manual pause now inherits the first caller's cancellation. Aborting that first signal makes the manual call return false without pausing; an already-aborted second caller can also incorrectly receive true.

**Root Cause**:
- Multiple concurrent pause calls share the same `_pausingPromise`
- If one caller provides an external signal that gets aborted, it aborts the shared deferral
- Other concurrent callers inherit the wrong signal's abort state
- The deferral coordination didn't distinguish between caller-initiated and system-initiated aborts

**Fix**:
1. When an external signal is provided with an internal controller:
   - Create an internal `AbortController` for deferrals
   - Listen to the external signal's abort event
   - Only abort the internal controller when the external signal aborts
   - This preserves each caller's cancellation semantics independently
2. `_pauseDeferralSignal` now tracks the active signal, allowing connection-close to abort deferrals independently
3. The `runPauseDeferrals()` method now chains abort events properly

**Code Changes**:
- Updated `runPauseDeferrals()` to handle external signals with separate internal controllers (lines ~437-468)
- Added event listener to chain external signal aborts to internal controller
- Both internal and external pause calls now have properly coordinated cancellation

---

## Summary of Changes

| File | Changes | Lines |
|------|---------|-------|
| CircuitManager.ts | Added `_pauseDeferralSignal` field, updated reconnect/resume logic, improved signal coordination in `runPauseDeferrals()` | ~87, 312-314, 403, 437-468, 591-598 |
| CircuitManagerServerPause.test.ts | Updated interface to include `pauseCore`, stubbed both `pause()` and `pauseCore()` | ~8, 24-30 |

## Test Results

All 313 tests pass, including the 4 pause deferral tests:
- ✓ awaits a registered pause deferral to completion before pausing
- ✓ still pauses when no pause deferral is registered  
- ✓ server-initiated pause fires every registered deferral before pausing
- ✓ client/auto pause fires every registered deferral before pausing
