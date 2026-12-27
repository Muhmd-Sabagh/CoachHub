import { NavigationEnd, NavigationError } from '@angular/router';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { handleMissingPageFile } from './missing-page-file';

const failed = (message = 'Failed to fetch dynamically imported module: https://x/chunk-OLD.js') => new NavigationError(1, '/plans', new TypeError(message));

describe('a page file that a release removed', () => {
  const open = vi.fn();
  beforeEach(() => { sessionStorage.clear(); open.mockReset(); });

  it('opens the address anew once, and again only after a page has opened', () => {
    handleMissingPageFile(failed(), sessionStorage, true, open);
    handleMissingPageFile(failed(), sessionStorage, true, open);
    expect(open.mock.calls).toEqual([['/plans']]);
    handleMissingPageFile(new NavigationEnd(2, '/plans', '/plans'), sessionStorage, true, open);
    handleMissingPageFile(failed(), sessionStorage, true, open);
    expect(open).toHaveBeenCalledTimes(2);
  });

  it('knows the wording of Firefox and Safari', () => {
    for (const message of ['error loading dynamically imported module: https://x/a.js', 'Importing a module script failed.']) {
      sessionStorage.clear();
      handleMissingPageFile(failed(message), sessionStorage, true, open);
    }
    expect(open).toHaveBeenCalledTimes(2);
  });

  it('leaves other errors alone, and does not reload without a connection', () => {
    handleMissingPageFile(failed('Boom'), sessionStorage, true, open);
    handleMissingPageFile(failed(), sessionStorage, false, open);
    expect(open).not.toHaveBeenCalled();
  });
});
