import { Component, inject } from '@angular/core';
import { ThemeId, ThemeService } from '../core/theme.service';
import { IconComponent } from './icon';

/** The designs the platform allows this centre, each drawn in its own colours; a click switches at once. */
@Component({
  selector: 'app-theme-picker',
  imports: [IconComponent],
  template: `
    <section class="card theme-picker" aria-labelledby="theme-title">
      <div>
        <h2 id="theme-title">التصميم</h2>
        <p class="muted">يتغير شكل البرنامج فورًا، ويبقى اختيارك على هذا الجهاز.</p>
      </div>
      <div class="theme-grid">
        @for (theme of themes.options(); track theme.id) {
          <button
            type="button"
            class="theme-option"
            [attr.aria-pressed]="themes.current() === theme.id"
            (click)="pick(theme.id)"
          >
            <span
              class="theme-preview"
              [class.top]="theme.layout === 'topnav'"
              [attr.data-theme]="theme.id"
              aria-hidden="true"
            >
              <span class="tp-side"></span>
              <span class="tp-main">
                <span class="tp-head"><span class="tp-button"></span></span>
                <span class="tp-tiles"><span></span><span></span><span></span></span>
                <span class="tp-rows"><span></span><span></span><span></span></span>
              </span>
            </span>
            <span class="theme-name">
              <span>{{ theme.nameAr }}</span>
              @if (themes.current() === theme.id) {
                <app-icon name="check" />
              }
            </span>
            <span class="theme-desc">{{ theme.description }}</span>
          </button>
        }
      </div>
    </section>
  `,
})
export class ThemePickerComponent {
  protected readonly themes = inject(ThemeService);

  protected pick(id: ThemeId): void {
    this.themes.setTheme(id);
  }
}
