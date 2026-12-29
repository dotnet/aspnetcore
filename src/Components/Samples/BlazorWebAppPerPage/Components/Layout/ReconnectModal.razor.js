// ---------------- UI wiring (Blazor reconnect modal) ----------------
const reconnectModal = document.getElementById("components-reconnect-modal");
reconnectModal.addEventListener("components-reconnect-state-changed", handleReconnectStateChanged);

const retryButton = document.getElementById("components-reconnect-button");
retryButton.addEventListener("click", retry);

const resumeButton = document.getElementById("components-resume-button");
resumeButton.addEventListener("click", resumeClick);

function handleReconnectStateChanged(event) {
 if (event.detail.state === "show") {
  reconnectModal.showModal();
 } else if (event.detail.state === "hide") {
  reconnectModal.close();
  } else if (event.detail.state === "failed") {
  document.addEventListener("visibilitychange", retryWhenDocumentBecomesVisible);
 } else if (event.detail.state === "rejected") {
  location.reload();
 }
}

let inRetry = false;

async function retry() {
 if (inRetry) return;
 inRetry = true;
document.removeEventListener("visibilitychange", retryWhenDocumentBecomesVisible);
 try {
  // Blazor reconnect contract:
  //  - true  => success (reconnected)
  //  - false => reached server but circuit unknown -> try resumeCircuit()
  //  - throw => couldn't reach server
  console.log("Attempting to reconnect");
  const successful = await Blazor.reconnect();
  if (!successful) {
   console.log("reconnect failed - Attempting to resume");
   const resumeSuccessful = await Blazor.resumeCircuit();
   if (!resumeSuccessful) {
    console.log("resume failed - reloading");
    location.reload();
   } else {
    console.log("resume success");
    reconnectModal.close();
   }
  } else {
    console.log("reconnect success");
  }
 } catch {
  // Server currently unreachable → retry when user brings tab to foreground
  console.log("Failed to reconnect");
  document.addEventListener("visibilitychange", retryWhenDocumentBecomesVisible);
 } finally {
  inRetry = false;
 }
}
async function retryWhenDocumentBecomesVisible() {
 if (document.visibilityState === "visible") {
  await retry();
 }
}
async function resumeClick() {
 try {
  const successful = await Blazor.resumeCircuit();
  if (!successful) location.reload();
 } catch {
  reconnectModal.classList.replace("components-reconnect-paused", "components-reconnect-resume-failed");
 }
}

let evt = null;

// --------------- Session actions used by the state machine ---------------
function suspend(reason) {
   if (typeof Blazor?.pauseCircuit !== "function") {
   wasSuspended = false;
   return;
  }
  console.log(`Pausing circuit`);
  evt = Blazor.pauseCircuit();
}

async function resumeFromSuspend(nextState) {
 console.log(`Resume from suspend`);
 try {
  if (evt !== null)
   await evt;
 } catch {
  //ignore
 }
 finally {
  evt = null;
 }
 await retry();
}

async function drop() {
  if (typeof Blazor?.disconnect !== "function") return;
 try {
  console.log(`Discarding session`);
  await Blazor.disconnect();
 } catch { }
}

// ---------------- Guideline state machine (active/passive/hidden/frozen/terminated) ----------------
const getState = () => {
 if (document.visibilityState === 'hidden') return 'hidden';
 if (document.hasFocus()) return 'active';
 return 'passive';
};

let state = getState();
let wasSuspended = false;
const supportsFreeze = 'onfreeze' in document;
const opts = { capture: true };

const stateChange = (nextState) => {
 const prevState = state;
 if (nextState === prevState) return;

 console.log(`State change: ${prevState} >>> ${nextState}`);

 // --- Suspend ---
 if (supportsFreeze) {
  if (nextState === 'frozen' && !wasSuspended) {
   wasSuspended = true;
   suspend('freeze');
  }
 } else {
  if (nextState === 'hidden' && !wasSuspended) {
   wasSuspended = true;
   suspend('hidden');
  }
 }

 // --- Wake (back to active/passive) ---
 if (wasSuspended && (nextState === 'active' || nextState === 'passive')) {
  wasSuspended = false;
  resumeFromSuspend(nextState);
 }

 // --- Drop (leaving/unload) ---
 if (nextState === 'terminated') {
  drop();
 }

 state = nextState;
};

// Lifecycle listeners following your guideline
['pageshow', 'focus', 'blur', 'visibilitychange', 'resume'].forEach((type) => {
 window.addEventListener(type, () => stateChange(getState()), opts);
});

// freeze → always 'frozen' (preferred suspend trigger if supported)
window.addEventListener('freeze', () => {
 stateChange('frozen');
}, opts);

// pagehide → 'frozen' (bfcache) or 'terminated' (leaving/unload)
window.addEventListener('pagehide', (event) => {
 stateChange(event.persisted ? 'frozen' : 'terminated');
}, opts);
