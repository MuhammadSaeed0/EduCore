import { Component, inject, input, model, output, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { OfflineCopyApi, OfflineOverview } from '../../core/api/offline-copy.api';
import {
  canSign,
  importKeyFile,
  openKey,
  passphraseMin,
  sealKey,
} from '../../core/offline-licence';
import { ConfirmService } from '../../shared/confirm';
import { FieldErrors, failureText, readApiFailure } from '../../shared/errors';
import { FieldErrorsComponent } from '../../shared/field-errors';
import { formatDateTime } from '../../shared/format';

/**
 * The seller's key on this page: put on the site once (sealed here with a passphrase, so the site
 * never holds it open), then opened with that passphrase to make codes. The open key lives in this
 * page only: leaving or reloading it locks the key again.
 */
@Component({
  selector: 'app-offline-key',
  imports: [ReactiveFormsModule, FieldErrorsComponent],
  template: `
    <section class="card" aria-labelledby="offline-key-title">
      <h2 id="offline-key-title">مفتاح الأكواد</h2>
      @if (!supported) {
        <p class="status error" role="alert">
          لا يمكن عمل الأكواد من هذا الرابط. افتح الموقع برابط يبدأ بـ
          <bdi dir="ltr">https</bdi>.
        </p>
      } @else if (signingKey()) {
        <p class="status success key-open" role="status">
          المفتاح مفتوح في هذه الصفحة، ويُقفل وحده عند الخروج منها.
        </p>
        <div class="actions">
          <button type="button" class="secondary lock" (click)="lock()">قفل المفتاح</button>
        </div>
      } @else if (overview().key && !replacing()) {
        <form class="unlock" [formGroup]="unlockForm" (ngSubmit)="unlock()" novalidate>
          <p class="muted">
            اكتب كلمة سر المفتاح لتعمل أكوادًا جديدة. حُفظ المفتاح في
            <bdi>{{ dateTime(overview().key!.updatedAtUtc) }}</bdi>، بواسطة
            {{ overview().key!.updatedBy }}.
          </p>
          <div class="field">
            <label for="key-passphrase">كلمة سر المفتاح</label>
            <input
              id="key-passphrase"
              type="password"
              formControlName="passphrase"
              autocomplete="off"
            />
            <app-field-errors [errors]="errors()" field="passphrase" [overrides]="messages" />
          </div>
          <div class="actions">
            <button type="submit" [disabled]="busy()">
              {{ busy() ? 'جاري الفتح…' : 'فتح المفتاح' }}
            </button>
          </div>
        </form>
        <details>
          <summary>نسيت كلمة السر، أو تريد تغيير المفتاح؟</summary>
          <p class="muted">
            كلمة السر لا تُسترجع، لكن يمكنك رفع ملف المفتاح من جديد بكلمة سر جديدة. وحذف المفتاح من
            الموقع لا يوقف الأكواد التي عملتها.
          </p>
          <div class="actions">
            <button type="button" class="secondary replace" (click)="replace()">
              رفع ملف المفتاح من جديد
            </button>
            <button type="button" class="danger remove" [disabled]="busy()" (click)="remove()">
              حذف المفتاح من الموقع
            </button>
          </div>
        </details>
      } @else {
        <form class="set-key" [formGroup]="setForm" (ngSubmit)="save()" novalidate>
          <p class="muted">
            كل كود يُوقَّع بمفتاح البيع، وهو ملف واحد على جهازك. اختره هنا مرة واحدة ليُحفظ على الموقع
            مقفولًا بكلمة سر تختارها. القفل يتم في متصفحك قبل الإرسال، فلا يصل المفتاح إلى الموقع
            مفتوحًا، ولا تصل إليه كلمة السر.
          </p>
          <div class="field">
            <span class="file-label">ملف المفتاح</span>
            <span class="file-picker">
              <input
                id="key-file"
                class="visually-hidden"
                type="file"
                accept=".pem"
                [disabled]="busy()"
                (change)="choose($any($event.target))"
              />
              <label for="key-file" class="button secondary">
                {{ file() ? 'اختيار ملف آخر' : 'اختيار الملف' }}
              </label>
              @if (file(); as f) {
                <span class="muted" dir="auto">{{ f.name }}</span>
              }
            </span>
            <small class="muted">
              اسمه <bdi dir="ltr">private-key.pem</bdi>، ومكانه مجلد
              <bdi dir="ltr">%USERPROFILE%\\.educore-license</bdi> على الجهاز الذي كنت تعمل منه
              الأكواد. الصق اسم المجلد في نافذة الاختيار لتصل إليه.
            </small>
            <app-field-errors [errors]="errors()" field="key" />
          </div>
          <div class="form-grid">
            <div class="field">
              <label for="new-passphrase">كلمة سر المفتاح</label>
              <input
                id="new-passphrase"
                type="password"
                formControlName="passphrase"
                autocomplete="new-password"
              />
              <app-field-errors [errors]="errors()" field="passphrase" [overrides]="messages" />
            </div>
            <div class="field">
              <label for="repeat-passphrase">كلمة سر المفتاح مرة أخرى</label>
              <input
                id="repeat-passphrase"
                type="password"
                formControlName="repeated"
                autocomplete="new-password"
              />
              <app-field-errors [errors]="errors()" field="repeated" [overrides]="messages" />
            </div>
          </div>
          <p class="muted">
            اختر كلمة سر طويلة غير كلمة مرور حسابك. لا أحد يستطيع استرجاعها، فاحتفظ بملف المفتاح في
            مكان آمن خارج الموقع: هو الطريقة الوحيدة لعمل الأكواد لو نسيتها.
          </p>
          <div class="actions">
            <button type="submit" [disabled]="busy()">
              {{ busy() ? 'جاري الحفظ…' : 'حفظ المفتاح' }}
            </button>
            @if (replacing()) {
              <button type="button" class="secondary" (click)="stopReplacing()">رجوع</button>
            }
          </div>
        </form>
      }
      @if (error(); as message) {
        <p class="status error" role="alert">{{ message }}</p>
      }
    </section>
  `,
  styles: `
    form {
      display: grid;
      grid-template-columns: minmax(0, 1fr);
      gap: 1rem;
    }

    .file-label {
      font-weight: 500;
    }

    summary {
      cursor: pointer;
    }

    details > * + * {
      margin-block-start: 0.75rem;
    }
  `,
})
export class OfflineKeyComponent {
  private readonly api = inject(OfflineCopyApi);
  private readonly confirm = inject(ConfirmService);
  private readonly fb = inject(NonNullableFormBuilder);

  readonly overview = input.required<OfflineOverview>();
  /** The open key, for the page to sign with; null while it is locked. */
  readonly signingKey = model<CryptoKey | null>(null);
  readonly changed = output<OfflineOverview>();

  protected readonly supported = canSign();
  protected readonly messages: Record<string, string> = {
    too_short: `كلمة السر قصيرة: ${passphraseMin} حرفًا على الأقل.`,
    mismatch: 'الكلمتان غير متطابقتين.',
    wrong_password: 'كلمة سر المفتاح غير صحيحة.',
  };

  protected readonly replacing = signal(false);
  protected readonly file = signal<File | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly errors = signal<FieldErrors>({});

  protected readonly unlockForm = this.fb.group({ passphrase: '' });
  protected readonly setForm = this.fb.group({ passphrase: '', repeated: '' });

  protected dateTime(utc: string): string {
    return formatDateTime(utc);
  }

  protected choose(input: HTMLInputElement): void {
    this.file.set(input.files?.[0] ?? null);
    this.errors.set({});
    input.value = '';
  }

  protected async save(): Promise<void> {
    const { passphrase, repeated } = this.setForm.getRawValue();
    const file = this.file();
    const local: FieldErrors = {};
    if (!file) {
      local['key'] = ['required'];
    }
    if (passphrase.length < passphraseMin) {
      local['passphrase'] = [passphrase ? 'too_short' : 'required'];
    } else if (repeated !== passphrase) {
      local['repeated'] = ['mismatch'];
    }
    this.error.set(null);
    this.errors.set(local);
    if (!file || Object.keys(local).length > 0) {
      return;
    }

    this.busy.set(true);
    try {
      const taken = await importKeyFile(await file.text(), this.overview().publicKey);
      if (!taken) {
        this.errors.set({ key: ['wrong_key'] });
        return;
      }
      const sealed = await sealKey(taken, passphrase);
      taken.pkcs8.fill(0);
      const overview = await firstValueFrom(this.api.setKey(sealed));
      this.stopReplacing();
      this.changed.emit(overview);
      this.signingKey.set(taken.key);
    } catch (error) {
      this.show(error);
    } finally {
      this.busy.set(false);
    }
  }

  protected async unlock(): Promise<void> {
    const { passphrase } = this.unlockForm.getRawValue();
    const { key, publicKey } = this.overview();
    this.error.set(null);
    this.errors.set(passphrase ? {} : { passphrase: ['required'] });
    if (!passphrase || !key) {
      return;
    }
    this.busy.set(true);
    const opened = await openKey(key, passphrase, publicKey);
    this.busy.set(false);
    if (opened) {
      this.unlockForm.reset();
      this.signingKey.set(opened);
    } else {
      this.errors.set({ passphrase: ['wrong_password'] });
    }
  }

  protected lock(): void {
    this.signingKey.set(null);
  }

  protected replace(): void {
    this.errors.set({});
    this.error.set(null);
    this.unlockForm.reset();
    this.replacing.set(true);
  }

  protected stopReplacing(): void {
    this.replacing.set(false);
    this.file.set(null);
    this.setForm.reset();
    this.errors.set({});
    this.error.set(null);
  }

  protected async remove(): Promise<void> {
    const ok = await this.confirm.ask(
      'حذف المفتاح من الموقع؟ الأكواد التي عملتها تظل تعمل، لكن لن تستطيع عمل أكواد جديدة من هنا حتى ترفع ملف المفتاح من جديد.',
      'حذف المفتاح',
    );
    if (!ok) {
      return;
    }
    this.busy.set(true);
    this.error.set(null);
    try {
      this.changed.emit(await firstValueFrom(this.api.removeKey()));
    } catch (error) {
      this.show(error);
    } finally {
      this.busy.set(false);
    }
  }

  private show(error: unknown): void {
    const failure = readApiFailure(error);
    if (failure.fields['key']) {
      this.errors.set(failure.fields);
    } else {
      this.error.set(failureText(error));
    }
  }
}
