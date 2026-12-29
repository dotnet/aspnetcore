// Blazor reconnect modal controls.
const reconnectModal = document.getElementById('components-reconnect-modal');
const retryButton = document.getElementById('components-reconnect-button');
const resumeButton = document.getElementById('components-resume-button');

let recoveryPromise = null;
let pausePromise = null;
let wasSuspended = false;

function closeModal() {
  if (reconnectModal?.open) {
    reconnectModal.close();
  }
}

function retryWhenDocumentBecomesVisible() {
  if (document.visibilityState === 'visible') {
    void retry();
  }
}

function handleReconnectStateChanged(event) {
  switch (event.detail.state) {
    case 'show':
      if (reconnectModal && !reconnectModal.open) {
        reconnectModal.showModal();
      }
      break;
    case 'hide':
      closeModal();
      break;
    case 'failed':
      document.addEventListener('visibilitychange', retryWhenDocumentBecomesVisible);
      break;
    case 'rejected':
      location.reload();
      break;
  }
}

// Share one recovery operation across automatic retry and manual resume.
function recover(resumeOnly = false) {
  if (recoveryPromise) {
    return recoveryPromise;
  }

  document.removeEventListener('visibilitychange', retryWhenDocumentBecomesVisible);
  recoveryPromise = (async () => {
    try {
      if (pausePromise) {
        // Wait for the pause attempt to settle before reconnecting.
        await pausePromise.catch(() => {});
      }

      const reconnected = resumeOnly ? false : await Blazor.reconnect();
      const successful = reconnected || await Blazor.resumeCircuit();
      if (!successful) {
        location.reload();
        return false;
      }

      closeModal();
      return true;
    } catch (error) {
      console.warn('Circuit recovery failed', error);
      if (resumeOnly) {
        reconnectModal?.classList.replace('components-reconnect-paused', 'components-reconnect-resume-failed');
      } else {
        document.addEventListener('visibilitychange', retryWhenDocumentBecomesVisible);
      }
      return false;
    } finally {
      recoveryPromise = null;
    }
  })();

  return recoveryPromise;
}

function retry() {
  return recover();
}

function resumeClick() {
  return recover(true);
}

function suspend() {
  if (typeof Blazor.pauseCircuit !== 'function') {
    wasSuspended = false;
    return;
  }

  try {
    pausePromise = Promise.resolve(Blazor.pauseCircuit());
    // Attach a rejection handler immediately, even if wake happens later.
    pausePromise.catch(() => {});
  } catch (error) {
    console.warn('Circuit pause failed', error);
    pausePromise = null;
  }
}

function resumeFromSuspend() {
  void retry();
}

async function drop() {
  if (typeof Blazor.disconnect !== 'function') {
    return;
  }

  try {
    await Blazor.disconnect();
  } catch (error) {
    console.warn('Circuit disconnect failed', error);
  }
}

function getState() {
  if (document.visibilityState === 'hidden') {
    return 'hidden';
  }

  return document.hasFocus() ? 'active' : 'passive';
}

let state = getState();
const supportsFreeze = 'onfreeze' in document;
const listenerOptions = { capture: true };

function stateChange(nextState) {
  if (nextState === state) {
    return;
  }

  state = nextState;

  if (!wasSuspended && (nextState === 'frozen' || (!supportsFreeze && nextState === 'hidden'))) {
    wasSuspended = true;
    suspend();
  } else if (wasSuspended && (nextState === 'active' || nextState === 'passive')) {
    wasSuspended = false;
    resumeFromSuspend();
  }

  if (nextState === 'terminated') {
    void drop();
  }
}

reconnectModal?.addEventListener('components-reconnect-state-changed', handleReconnectStateChanged);
retryButton?.addEventListener('click', retry);
resumeButton?.addEventListener('click', resumeClick);

['pageshow', 'focus', 'blur', 'visibilitychange', 'resume'].forEach((type) => {
  window.addEventListener(type, () => stateChange(getState()), listenerOptions);
});

window.addEventListener('freeze', () => stateChange('frozen'), listenerOptions);
window.addEventListener('pagehide', (event) => {
  stateChange(event.persisted ? 'frozen' : 'terminated');
}, listenerOptions);
