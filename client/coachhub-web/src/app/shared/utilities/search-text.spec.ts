import { describe, expect, it } from 'vitest';
import { searchText } from './search-text';

describe('searchText', () => {
  it('treats loose Arabic spellings as the same word', () => {
    for (const [typed, stored] of [['أرز', 'ارز'], ['إجاص', 'اجاص'], ['آيس', 'ايس'], ['جبنه', 'جبنة'], ['مشوى', 'مشوي'], ['رُزّ', 'رز'], ['لـــبن', 'لبن']])
      expect(searchText(typed)).toBe(searchText(stored));
  });
  it('ignores case and keeps the other hamzas apart', () => {
    expect(searchText('Brown RICE')).toBe('brown rice');
    expect(searchText('لؤلؤ')).not.toBe(searchText('لولو'));
  });
});
