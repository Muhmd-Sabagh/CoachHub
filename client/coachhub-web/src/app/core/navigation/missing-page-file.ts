import { DOCUMENT, inject, provideEnvironmentInitializer } from '@angular/core';
import { Event, NavigationEnd, NavigationError, Router } from '@angular/router';

const storageKey = 'coachhub.reloadedFor';
/** How Chrome and Edge, Firefox, and Safari report a script file that could not be loaded. */
const missingFile = /dynamically imported module|importing a module script failed/i;

/**
 * A release replaces the page files, so a tab opened before it asks for files that are gone. Opening the address anew
 * gets the new version. Once per address: if that doesn't help either, the error stays an error instead of a loop.
 */
export function handleMissingPageFile(event: Event, storage: Storage, online: boolean, open: (url: string) => void): void {
  if (event instanceof NavigationEnd) storage.removeItem(storageKey);
  if (!(event instanceof NavigationError) || !online || !missingFile.test(String((event.error as Error | undefined)?.message ?? event.error))) return;
  if (storage.getItem(storageKey) === event.url) return;
  storage.setItem(storageKey, event.url);
  open(event.url);
}

export const provideMissingPageFileReload = () => provideEnvironmentInitializer(() => {
  const window = inject(DOCUMENT).defaultView;
  if (window) inject(Router).events.subscribe(event => handleMissingPageFile(event, window.sessionStorage, window.navigator.onLine, url => window.location.assign(url)));
});
