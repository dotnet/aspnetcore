// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { DotNetObject } from './JSInterop/Microsoft.JSInterop';

export const InputFile = {
  init,
  toImageFile,
  readFileData,
};

interface BrowserFile {
  id: number;
  lastModified: string;
  name: string;
  size: number;
  contentType: string;
  blob: Blob;
}

export interface InputElement extends HTMLInputElement {
  _blazorInputFileNextFileId: number;
  _blazorFilesById: { [id: number]: BrowserFile };
}

interface PendingChange {
  files: unknown[];
}

const pendingChanges = new WeakMap<InputElement, PendingChange>();

function init(callbackWrapper: DotNetObject, elem: InputElement): void {
  elem._blazorInputFileNextFileId = 0;

  elem.addEventListener('click', function(): void {
    // Permits replacing an existing file with a new one of the same file name.
    elem.value = '';
  });

  elem.addEventListener('change', function(): void {
    // Reduce to purely serializable data, plus an index by ID.
    elem._blazorFilesById = {};

    const fileList = Array.prototype.map.call(elem.files, function(file: File): BrowserFile {
      const result = {
        id: ++elem._blazorInputFileNextFileId,
        lastModified: new Date(file.lastModified).toISOString(),
        name: file.name,
        size: file.size,
        contentType: file.type,
        readPromise: undefined,
        arrayBuffer: undefined,
        blob: file,
      };

      elem._blazorFilesById[result.id] = result;

      return result;
    });

    notifyChange(callbackWrapper, elem, fileList);
  });

  // The 'cancel' event is fired when the user cancels the file picker dialog.
  // This event is part of the HTML5 standard and is supported in modern browsers.
  // For browsers that don't support this event, it will be silently ignored.
  elem.addEventListener('cancel', function(): void {
    // Notify with an empty list when the file dialog is cancelled.
    elem._blazorFilesById = {};
    notifyChange(callbackWrapper, elem, []);
  });
}

function notifyChange(callbackWrapper: DotNetObject, elem: InputElement, files: unknown[]): Promise<void> {
  const pending = pendingChanges.get(elem);
  if (pending) {
    // Older selections no longer have valid file references, so retain only the latest change.
    pending.files = files;
    return Promise.resolve();
  }

  const connection = callbackWrapper._waitForConnection();
  if (connection) {
    const change = { files };
    pendingChanges.set(elem, change);
    return notifyChangeAfterConnection(callbackWrapper, elem, change, connection);
  }

  return callbackWrapper.invokeMethodAsync('NotifyChange', files);
}

async function notifyChangeAfterConnection(callbackWrapper: DotNetObject, elem: InputElement, change: PendingChange, connection: Promise<boolean>): Promise<void> {
  try {
    if (!await connection) {
      return;
    }
  } finally {
    pendingChanges.delete(elem);
  }

  if (!elem.isConnected) {
    return;
  }

  await callbackWrapper.invokeMethodAsync('NotifyChange', change.files);
}

async function toImageFile(elem: InputElement, fileId: number, format: string, maxWidth: number, maxHeight: number): Promise<BrowserFile> {
  const originalFile = getFileById(elem, fileId);

  const loadedImage = await new Promise(function(resolve: (loadedImage: HTMLImageElement) => void): void {
    const originalFileImage = new Image();
    originalFileImage.onload = function(): void {
      URL.revokeObjectURL(originalFileImage.src);
      resolve(originalFileImage);
    };
    originalFileImage.onerror = function(): void {
      originalFileImage.onerror = null;
      URL.revokeObjectURL(originalFileImage.src);
    };
    originalFileImage.src = URL.createObjectURL(originalFile['blob']);
  });

  const resizedImageBlob = await new Promise(function(resolve: BlobCallback): void {
    const desiredWidthRatio = Math.min(1, maxWidth / loadedImage.width);
    const desiredHeightRatio = Math.min(1, maxHeight / loadedImage.height);
    const chosenSizeRatio = Math.min(desiredWidthRatio, desiredHeightRatio);

    const canvas = document.createElement('canvas');
    canvas.width = Math.round(loadedImage.width * chosenSizeRatio);
    canvas.height = Math.round(loadedImage.height * chosenSizeRatio);
    canvas.getContext('2d')?.drawImage(loadedImage, 0, 0, canvas.width, canvas.height);
    canvas.toBlob(resolve, format);
  });

  const result: BrowserFile = {
    id: ++elem._blazorInputFileNextFileId,
    lastModified: originalFile.lastModified,
    name: originalFile.name,
    size: resizedImageBlob?.size || 0,
    contentType: format,
    blob: resizedImageBlob ? resizedImageBlob : originalFile.blob,
  };

  elem._blazorFilesById[result.id] = result;

  return result;
}

// Keep this async so that a missing file is reported as a rejected promise rather than a synchronous throw.
// eslint-disable-next-line require-await
async function readFileData(elem: InputElement, fileId: number): Promise<Blob> {
  const file = getFileById(elem, fileId);
  return file.blob;
}

export function getFileById(elem: InputElement, fileId: number): BrowserFile {
  const file = elem._blazorFilesById[fileId];

  if (!file) {
    throw new Error(`There is no file with ID ${fileId}. The file list may have changed. See https://aka.ms/aspnet/blazor-input-file-multiple-selections.`);
  }

  return file;
}
