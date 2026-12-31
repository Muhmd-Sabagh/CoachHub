import { ActivatedRouteSnapshot, BaseRouteReuseStrategy } from '@angular/router';

/**
 * Opens a screen afresh when its address names another record: a notification about client B, followed from client A's
 * profile, must not leave A on the screen. Screens read their `:id` once, when they open.
 */
export class RecordRouteReuse extends BaseRouteReuseStrategy {
  override shouldReuseRoute(future: ActivatedRouteSnapshot, current: ActivatedRouteSnapshot): boolean {
    return super.shouldReuseRoute(future, current) && future.params['id'] === current.params['id'];
  }
}
