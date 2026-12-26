import { EMPTY, Observable, expand, reduce } from 'rxjs';
import { PagedResult } from '../models/paged-result';

/** Every item of a paged list, one page after the other: for pickers, which must not stop at the first 100 records. */
export function allPages<T>(fetch: (pageNumber: number) => Observable<PagedResult<T>>): Observable<T[]> {
  return fetch(1).pipe(
    expand(page => (page.pageNumber < page.totalPages ? fetch(page.pageNumber + 1) : EMPTY)),
    reduce((items, page) => [...items, ...page.items], [] as T[]),
  );
}
