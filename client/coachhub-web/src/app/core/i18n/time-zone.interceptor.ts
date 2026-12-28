import { HttpInterceptorFn } from '@angular/common/http';
import { environment } from '../../../environments/environment';

/** Tells the API how many minutes the reader is ahead of UTC, so its "today" is the reader's day, not the UTC one. */
export const timeZoneInterceptor: HttpInterceptorFn = (request, next) =>
  request.url.startsWith(environment.apiBaseUrl)
    ? next(request.clone({ setHeaders: { 'X-Utc-Offset': String(-new Date().getTimezoneOffset()) } }))
    : next(request);
