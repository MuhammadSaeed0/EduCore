import { Injectable } from '@angular/core';

/** Loads the whole app again, so everything in it starts afresh. */
@Injectable({ providedIn: 'root' })
export class PageReload {
  reload(): void {
    location.reload();
  }

  /** Opens a page of this site as if its address had just been typed. */
  open(url: string): void {
    location.replace(url);
  }
}
