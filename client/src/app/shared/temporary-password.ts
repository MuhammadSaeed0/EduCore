import {
  Component,
  ElementRef,
  Injector,
  afterNextRender,
  inject,
  input,
  output,
  viewChild,
} from '@angular/core';
import { CopyButton } from './copy-button';

/**
 * The temporary password the server made for someone, shown once to whoever reset it. The page
 * keeps it in memory only, and drops it when this is closed or something else is opened.
 */
@Component({
  selector: 'app-temporary-password',
  imports: [CopyButton],
  template: `
    <section aria-labelledby="temporary-password-title">
      <h3 #title id="temporary-password-title" tabindex="-1">
        كلمة المرور المؤقتة لـ {{ name() }}
      </h3>
      <div class="value">
        <code dir="ltr">{{ password() }}</code>
        <app-copy-button [text]="password()" label="نسخ" />
      </div>
      <p class="muted">
        لن تظهر مرة أخرى، فأرسلها لصاحب الحساب الآن بطريقة آمنة. عند دخوله بها يطلب منه الموقع
        اختيار كلمة مرور خاصة به. جلساته المفتوحة تنتهي خلال دقيقتين.
      </p>
      <div class="actions">
        <button type="button" class="done" (click)="closed.emit()">تم</button>
      </div>
    </section>
  `,
  styles: `
    section {
      display: grid;
      gap: 0.75rem;
      margin-block-start: 1rem;
      padding: 1rem;
      border: 1px solid var(--border);
      border-radius: var(--radius-md);
      background: var(--surface-2);
    }

    h3 {
      margin: 0;
      outline: none;
    }

    .value {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 0.75rem;
    }

    code {
      padding: 0.5rem 0.85rem;
      border: 1px solid var(--border);
      border-radius: var(--radius-md);
      background: var(--surface);
      font-size: 1.2rem;
      letter-spacing: 0.04em;
      user-select: all;
    }
  `,
})
export class TemporaryPasswordComponent {
  readonly name = input.required<string>();
  readonly password = input.required<string>();
  readonly closed = output<void>();

  private readonly title = viewChild.required<ElementRef<HTMLElement>>('title');

  constructor() {
    // It opens below the list, which may be off a phone's screen.
    afterNextRender(() => this.title().nativeElement.focus(), { injector: inject(Injector) });
  }
}
