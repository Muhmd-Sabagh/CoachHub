import { I18nService } from '../../core/i18n/i18n.service';

const megabyte = 1024 * 1024;

/** The API's upload limits in megabytes (MediaService, BrandingService, AccountService). */
export const uploadLimits = { brandImage: 1, avatar: 5, image: 20, video: 50, shared: 50 } as const;

/**
 * Why a chosen file can't be uploaded, or null when its size is fine. Checked before sending, so nobody spends phone
 * data on an upload the server refuses. The name is isolated, so an English one keeps its order in Arabic.
 */
export function fileTooLarge(file: File, limit: number, i18n: I18nService): string | null {
  return file.size > limit * megabyte ? i18n.translate('files.tooLarge', { name: `\u2068${file.name}\u2069`, limit }) : null;
}

/** A file's size with its unit in the interface language. */
export function fileSize(bytes: number, i18n: I18nService): string {
  if (bytes < 1024) return i18n.translate('files.size.bytes', { size: i18n.formatNumber(bytes) });
  if (bytes < megabyte) return i18n.translate('files.size.kilobytes', { size: i18n.formatNumber(Math.round(bytes / 1024)) });
  return i18n.translate('files.size.megabytes', { size: i18n.formatNumber(bytes / megabyte, '1.1-1') });
}
