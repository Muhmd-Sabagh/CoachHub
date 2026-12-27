import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { openFile, saveFile } from './open-file';

describe('openFile', () => {
  let clicked: string[];

  beforeEach(() => {
    clicked = [];
    vi.useFakeTimers();
    vi.stubGlobal('URL', Object.assign(URL, { createObjectURL: () => 'blob:x', revokeObjectURL: () => undefined }));
    vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (this: HTMLAnchorElement) {
      clicked.push(this.hasAttribute('download') ? `save ${this.download}` : 'tab');
    });
  });
  afterEach(() => { vi.useRealTimers(); vi.restoreAllMocks(); vi.unstubAllGlobals(); });

  const pdf = new Blob(['x'], { type: 'application/pdf' });
  const viewer = (enabled: boolean) => vi.stubGlobal('navigator', { pdfViewerEnabled: enabled });

  it('shows a PDF in a tab only where the browser has a viewer, and saves it under its name elsewhere', () => {
    viewer(true);
    openFile(pdf, 'guide.pdf');
    viewer(false);
    openFile(pdf, 'guide.pdf');
    expect(clicked).toEqual(['tab', 'save guide.pdf']);
  });

  it('shows images and videos, and saves everything else', () => {
    viewer(true);
    openFile(new Blob([], { type: 'image/png' }), 'a.png');
    openFile(new Blob([], { type: 'video/mp4' }), 'a.mp4');
    openFile(new Blob([], { type: 'text/plain' }), 'a.txt');
    saveFile(pdf, 'plan.pdf');
    expect(clicked).toEqual(['tab', 'tab', 'save a.txt', 'save plan.pdf']);
  });
});
