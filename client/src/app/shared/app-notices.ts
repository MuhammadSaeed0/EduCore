import { Component, inject, signal } from '@angular/core';
import { PageReload } from '../core/page-reload';
import { UpdateService } from '../core/update.service';

/** Bars above every page: the device lost its connection, or a new version is waiting. */
@Component({
  selector: 'app-notices',
  host: {
    class: 'app-notices no-print',
    '(window:offline)': 'offline.set(true)',
    '(window:online)': 'offline.set(false)',
  },
  template: `
    @if (offline()) {
      <p class="app-notice" role="status" data-notice="offline">
        لا يوجد اتصال بالإنترنت. لن يُحفظ أي شيء حتى يعود الاتصال.
      </p>
    }
    @if (updates.ready()) {
      <div class="app-notice" role="status" data-notice="update">
        <span>يوجد تحديث. احفظ ما تكتبه، ثم أعد التحميل.</span>
        <button type="button" class="secondary" (click)="pages.reload()">إعادة التحميل</button>
      </div>
    }
  `,
})
export class AppNoticesComponent {
  protected readonly updates = inject(UpdateService);
  protected readonly pages = inject(PageReload);
  protected readonly offline = signal(!navigator.onLine);
}
