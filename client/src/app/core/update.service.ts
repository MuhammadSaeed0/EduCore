import { DOCUMENT, DestroyRef, Injectable, inject, signal } from '@angular/core';
import { SwUpdate } from '@angular/service-worker';

/** How often, at most, an open page asks whether the site has a new version. */
const checkEveryMs = 60 * 60 * 1000;

/**
 * Knows when a new version of the app is on the device and waiting for a reload. The browser asks
 * by itself when a page is opened; this also asks from a page left open for days, as at a
 * reception desk. It never reloads: someone may be in the middle of a form.
 */
@Injectable({ providedIn: 'root' })
export class UpdateService {
  readonly ready = signal(false);

  /** Missing where the app runs without a service worker. */
  private readonly worker = inject(SwUpdate, { optional: true });
  private readonly doc = inject(DOCUMENT);
  private lastCheck = Date.now();

  constructor() {
    const worker = this.worker;
    if (!worker?.isEnabled) {
      return;
    }
    const updates = worker.versionUpdates.subscribe((event) => {
      if (event.type === 'VERSION_READY') {
        this.ready.set(true);
      }
    });
    // The browser dropped part of the stored copy: only a reload fetches it whole again.
    const broken = worker.unrecoverable.subscribe(() => this.ready.set(true));

    const check = () => this.check();
    this.doc.addEventListener('visibilitychange', check);
    const timer = setInterval(check, checkEveryMs / 4);
    inject(DestroyRef).onDestroy(() => {
      updates.unsubscribe();
      broken.unsubscribe();
      this.doc.removeEventListener('visibilitychange', check);
      clearInterval(timer);
    });
  }

  private check(): void {
    if (
      this.doc.visibilityState !== 'visible' ||
      this.ready() ||
      Date.now() - this.lastCheck < checkEveryMs
    ) {
      return;
    }
    this.lastCheck = Date.now();
    // A check that fails (no connection) is simply made again later.
    this.worker?.checkForUpdate().catch(() => undefined);
  }
}
