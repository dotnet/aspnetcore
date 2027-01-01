// The media page's JavaScript. The videos play a stream of a canvas that changes color, so they play without a media
// file. The test checks what happens through the page's state: whether a video plays, and window.autoPauseLock.
let shadowVideo;
let releaseLock;

export function initialize() {
  const root = document.getElementById('shadow-media-host').attachShadow({ mode: 'open' });
  shadowVideo = document.createElement('video');
  shadowVideo.loop = true;
  root.appendChild(shadowVideo);
  document.getElementById('start-video').dataset.ready = 'true';
}

function playCanvas(video) {
  if (!video.srcObject) {
    const canvas = document.createElement('canvas');
    canvas.width = 2;
    canvas.height = 2;
    const context = canvas.getContext('2d');
    setInterval(() => {
      context.fillStyle = `#${Math.floor(Math.random() * 0xffffff).toString(16).padStart(6, '0')}`;
      context.fillRect(0, 0, 2, 2);
    }, 100);
    video.srcObject = canvas.captureStream();
  }

  return video.play();
}

const video = () => document.getElementById('media-video');

window.autoPauseMedia = {
  play: () => playCanvas(video()),
  mute: () => { video().muted = true; },
  pause: () => video().pause(),
  enterPictureInPicture: () => video().requestPictureInPicture(),
  exitPictureInPicture: () => document.exitPictureInPicture(),
  playInShadowRoot: () => playCanvas(shadowVideo),
  isPlayingInShadowRoot: () => !shadowVideo.paused,
  acquireLock() {
    navigator.locks.request('auto-pause-test', () => {
      window.autoPauseLock = 'held';
      return new Promise(resolve => releaseLock = resolve);
    });
  },
  releaseLock() {
    releaseLock();
    window.autoPauseLock = 'released';
  },
};
