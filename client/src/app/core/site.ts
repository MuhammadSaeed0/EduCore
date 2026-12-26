import { inject } from '@angular/core';
import { CanMatchFn } from '@angular/router';
import { map } from 'rxjs';
import { CentreService } from './centre.service';

/** What the platform administration site calls itself. */
export const platformTitle = 'إدارة المنصة';

/**
 * Whether the address itself is a secret, given to a guardian to open one report. Such a page is
 * not offered as an app, and keeps nothing on the device.
 */
export function isPrivateLink(path: string): boolean {
  return path.startsWith('/r/');
}

/**
 * Matches routes for one kind of site: a centre's site or the platform administration site.
 * The server decides which one this host is; routes of the other kind never load here.
 */
export function siteMatch(site: 'centre' | 'platform'): CanMatchFn {
  return () =>
    inject(CentreService)
      .current()
      .pipe(map((lookup) => (lookup.kind === 'platform') === (site === 'platform')));
}
