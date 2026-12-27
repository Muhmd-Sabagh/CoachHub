/**
 * Opens a fetched file in a new tab. A type the browser can't show there is saved under `name` instead; phones often
 * have no PDF viewer, and would otherwise save it under a meaningless one.
 */
export function openFile(blob: Blob, name = ''): void {
  openLink(blob, canShow(blob.type) ? null : name);
}

/** Saves a fetched file under its name. */
export function saveFile(blob: Blob, name: string): void { openLink(blob, name); }

/** Whether the browser shows PDF files itself, in a tab or a frame. */
export function showsPdf(): boolean { return navigator.pdfViewerEnabled !== false; }

function canShow(type: string): boolean {
  return type.startsWith('image/') || type.startsWith('video/') || (type.startsWith('application/pdf') && showsPdf());
}

function openLink(blob: Blob, downloadAs: string | null): void {
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.target = '_blank';
  link.rel = 'noopener';
  if (downloadAs !== null) link.download = downloadAs;
  link.click();
  setTimeout(() => URL.revokeObjectURL(url), 60_000);
}
