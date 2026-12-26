/**
 * Text for searching names: lower case, and without the Arabic spelling differences that people type loosely (hamza on
 * alef, ta marbuta, alef maqsura, diacritics, tatweel). The server folds names the same way; keep the two in step.
 */
export function searchText(text: string): string {
  return text.toLocaleLowerCase()
    .replace(/[\u064B-\u0652\u0670\u0640]/g, '')
    .replace(/[أإآٱ]/g, 'ا')
    .replace(/ى/g, 'ي')
    .replace(/ة/g, 'ه');
}
