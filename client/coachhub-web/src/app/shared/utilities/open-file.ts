/** Opens a fetched file in a new tab, or saves it under `downloadAs` when the browser cannot show its type. */
export function openFile(blob: Blob, downloadAs?: string): void {
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.target = '_blank';
  link.rel = 'noopener';
  if (downloadAs) link.download = downloadAs;
  link.click();
  setTimeout(() => URL.revokeObjectURL(url), 60_000);
}
