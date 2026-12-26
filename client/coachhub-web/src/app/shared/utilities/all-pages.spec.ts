import { of } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { allPages } from './all-pages';

describe('allPages', () => {
  const pages = [['a', 'b'], ['c', 'd'], ['e']];
  const page = (pageNumber: number, totalPages: number, items: string[]) =>
    of({ items, pageNumber, pageSize: 2, totalCount: 5, totalPages });

  it('collects every page in order', () => {
    const fetch = vi.fn((n: number) => page(n, 3, pages[n - 1]));
    let all: string[] = [];
    allPages(fetch).subscribe(items => (all = items));
    expect(all).toEqual(['a', 'b', 'c', 'd', 'e']);
    expect(fetch).toHaveBeenCalledTimes(3);
  });

  it('asks once when there is nothing', () => {
    const fetch = vi.fn((n: number) => page(n, 0, []));
    let all: string[] | null = null;
    allPages(fetch).subscribe(items => (all = items));
    expect(all).toEqual([]);
    expect(fetch).toHaveBeenCalledTimes(1);
  });
});
