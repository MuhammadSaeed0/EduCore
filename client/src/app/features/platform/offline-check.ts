import { Component, inject, input, signal } from '@angular/core';
import {
  OfflineLicence,
  OfflinePublicKey,
  checkCode,
  formatDeviceId,
} from '../../core/offline-licence';
import { Clock } from '../../shared/clock';
import { formatDate } from '../../shared/format';

/** Reads any activation code: who it is for, on which device and until when. */
@Component({
  selector: 'app-offline-check',
  template: `
    <section class="card" aria-labelledby="check-title">
      <h2 id="check-title">فحص كود</h2>
      <form (submit)="$event.preventDefault(); check(code.value)">
        <div class="field">
          <label for="check-code">الصق الكود لتعرف لمن هو، وعلى أي جهاز، وحتى متى</label>
          <textarea
            #code
            id="check-code"
            rows="3"
            dir="ltr"
            spellcheck="false"
            autocomplete="off"
          ></textarea>
        </div>
        <div class="actions">
          <button type="submit" class="secondary">فحص الكود</button>
        </div>
      </form>
      <div aria-live="polite">
        @if (licence(); as l) {
          <p class="status success">كود سليم، معمول بمفتاحك.</p>
          <dl class="details">
            <dt>العميل</dt>
            <dd>{{ l.name }}</dd>
            <dt>تاريخ العمل</dt>
            <dd>{{ date(l.issued) }}</dd>
            <dt>الجهاز</dt>
            <dd>
              @if (l.device) {
                <bdi dir="ltr">{{ deviceText(l.device) }}</bdi>
              } @else {
                أي جهاز
              }
            </dd>
            <dt>المدة</dt>
            <dd>{{ term(l) }}</dd>
          </dl>
        } @else if (problem()) {
          <p class="status error">{{ problem() }}</p>
        }
      </div>
    </section>
  `,
  styles: `
    form {
      display: grid;
      gap: 1rem;
    }

    dl {
      margin-block-start: 1rem;
    }
  `,
})
export class OfflineCheckComponent {
  private readonly clock = inject(Clock);

  readonly publicKey = input.required<OfflinePublicKey>();

  protected readonly licence = signal<OfflineLicence | null>(null);
  protected readonly problem = signal<string | null>(null);

  protected async check(code: string): Promise<void> {
    const licence = code.trim() ? await checkCode(code, this.publicKey()) : null;
    this.licence.set(licence);
    this.problem.set(
      licence
        ? null
        : code.trim()
          ? 'هذا الكود غير صحيح: ليس معمولًا بمفتاحك، أو تغيّر فيه حرف.'
          : 'الصق الكود أولًا.',
    );
  }

  protected date(value: string): string {
    return formatDate(value);
  }

  protected deviceText(id: string): string {
    return formatDeviceId(id);
  }

  protected term(licence: OfflineLicence): string {
    if (!licence.expires) {
      return 'بلا نهاية';
    }
    return licence.expires < this.clock.today()
      ? `انتهى بعد يوم ${formatDate(licence.expires)}`
      : `يعمل حتى يوم ${formatDate(licence.expires)}`;
  }
}
