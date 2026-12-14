import { Component, OnInit, computed, inject, input, signal } from '@angular/core';
import {
  BrandingApi,
  BrandingImage,
  BrandingInput,
  BrandingSettings,
  imageMaxBytes,
} from '../core/api/branding.api';
import {
  BrandingDensity,
  BrandingLayout,
  LoginStyle,
  defaultPrimaryColor,
  isReadable,
  textOn,
} from '../core/branding';
import { CentreService } from '../core/centre.service';
import { FieldErrors, errorMessage, readApiFailure } from './errors';
import { FieldErrorsComponent } from './field-errors';

export const receiptFooterMaxLength = 150;

/**
 * Edits a centre's look with a live preview: the signed-in manager's centre, or with
 * `centreId` any centre on the platform site. The server applies the same rules to both.
 */
@Component({
  selector: 'app-branding-editor',
  imports: [FieldErrorsComponent],
  template: `
    <section class="card branding-editor" aria-labelledby="branding-title">
      <h2 id="branding-title">شكل السنتر</h2>
      @if (loadError(); as message) {
        <p class="status error" role="alert">{{ message }}</p>
      }

      @if (settings(); as s) {
        <div
          class="branding-preview"
          aria-hidden="true"
          [style.--preview-accent]="previewColor()"
          [style.--preview-text]="previewText()"
        >
          <div class="preview-bar">
            @if (logoUrl(); as logo) {
              <img class="logo" [src]="logo" alt="" />
            }
            <strong>{{ centreName() }}</strong>
          </div>
          <div class="preview-body">
            <span class="preview-link">رابط</span>
            <span class="preview-button">زر</span>
          </div>
        </div>

        <fieldset>
          <legend>اللون الأساسي</legend>
          <div class="inline-form">
            <input
              id="brand-color"
              type="color"
              [value]="color() ?? defaultColor"
              (input)="setColor($any($event.target).value)"
            />
            <span dir="ltr">{{ color() ?? defaultColor }}</span>
            <button
              type="button"
              class="secondary"
              [disabled]="color() === null"
              (click)="setColor(null)"
            >
              اللون الافتراضي
            </button>
          </div>
          @if (color() && !readable()) {
            <p class="field-error" role="alert">{{ lowContrast }}</p>
          }
          <app-field-errors [errors]="errors()" field="primaryColor" />
        </fieldset>

        <fieldset>
          <legend>المسافات</legend>
          <label class="toggle">
            <input
              type="radio"
              name="density"
              [checked]="density() === 1"
              (change)="density.set(1)"
            />
            مريحة
          </label>
          <label class="toggle">
            <input
              type="radio"
              name="density"
              [checked]="density() === 2"
              (change)="density.set(2)"
            />
            مضغوطة، لعرض بيانات أكثر في الشاشة
          </label>
          <app-field-errors [errors]="errors()" field="density" />
        </fieldset>

        <fieldset>
          <legend>القائمة</legend>
          <label class="toggle">
            <input type="radio" name="layout" [checked]="layout() === 1" (change)="layout.set(1)" />
            جانبية
          </label>
          <label class="toggle">
            <input
              type="radio"
              name="layout"
              [checked]="layout() === 2"
              [disabled]="!s.advancedEnabled"
              (change)="layout.set(2)"
            />
            علوية
          </label>
          <app-field-errors [errors]="errors()" field="layout" />
        </fieldset>

        <fieldset>
          <legend>صفحة الدخول</legend>
          <label class="toggle">
            <input
              type="radio"
              name="login-style"
              [checked]="loginStyle() === 1"
              (change)="loginStyle.set(1)"
            />
            بسيطة
          </label>
          <label class="toggle">
            <input
              type="radio"
              name="login-style"
              [checked]="loginStyle() === 2"
              (change)="loginStyle.set(2)"
            />
            شريط بلون السنتر
          </label>
          <label class="toggle">
            <input
              type="radio"
              name="login-style"
              [checked]="loginStyle() === 3"
              [disabled]="!s.advancedEnabled || !s.hasLoginImage"
              (change)="loginStyle.set(3)"
            />
            صورة السنتر
          </label>
          <app-field-errors [errors]="errors()" field="loginStyle" />
        </fieldset>

        @if (!s.advancedEnabled) {
          <p class="muted">
            القائمة العلوية وصورة صفحة الدخول متاحتان مع ميزة "تخصيص الشكل المتقدم" في الخطة
            الكاملة.
          </p>
        }

        <div class="field">
          <label for="brand-footer">سطر أسفل الإيصال</label>
          <input
            id="brand-footer"
            [maxLength]="footerMaxLength"
            [value]="footer()"
            (input)="footer.set($any($event.target).value)"
            placeholder="مثال: شكرًا لثقتكم"
          />
          <app-field-errors [errors]="errors()" field="receiptFooter" />
        </div>

        @if (saved()) {
          <p class="status success" role="status">تم حفظ الشكل.</p>
        }
        <div class="actions">
          <button type="button" [disabled]="busy()" (click)="save()">حفظ الشكل</button>
        </div>

        <fieldset>
          <legend>الشعار</legend>
          <p class="muted">PNG أو JPEG أو WebP، حتى 200 كيلوبايت.</p>
          @if (logoUrl(); as logo) {
            <img class="logo" [src]="logo" alt="الشعار الحالي" />
          }
          <div class="inline-form">
            <input
              id="brand-logo"
              type="file"
              accept="image/png,image/jpeg,image/webp"
              [disabled]="busy()"
              (change)="upload('logo', $any($event.target))"
            />
            @if (s.hasLogo) {
              <button type="button" class="secondary" [disabled]="busy()" (click)="remove('logo')">
                حذف الشعار
              </button>
            }
          </div>
          @if (imageError()['logo']; as message) {
            <p class="field-error" role="alert">{{ message }}</p>
          }
        </fieldset>

        @if (s.advancedEnabled) {
          <fieldset>
            <legend>صورة صفحة الدخول</legend>
            <p class="muted">
              PNG أو JPEG أو WebP، حتى 1 ميجابايت.
              {{ s.hasLoginImage ? 'تم رفع صورة.' : 'لم يتم رفع صورة بعد.' }}
            </p>
            <div class="inline-form">
              <input
                id="brand-login-image"
                type="file"
                accept="image/png,image/jpeg,image/webp"
                [disabled]="busy()"
                (change)="upload('login-image', $any($event.target))"
              />
              @if (s.hasLoginImage) {
                <button
                  type="button"
                  class="secondary"
                  [disabled]="busy()"
                  (click)="remove('login-image')"
                >
                  حذف الصورة
                </button>
              }
            </div>
            @if (imageError()['login-image']; as message) {
              <p class="field-error" role="alert">{{ message }}</p>
            }
          </fieldset>
        }
      }
    </section>
  `,
})
export class BrandingEditorComponent implements OnInit {
  private readonly api = inject(BrandingApi);
  private readonly centres = inject(CentreService);

  /** A centre on the platform site; leave out for the signed-in manager's own centre. */
  readonly centreId = input<number | null>(null);
  /** The name shown in the preview on the platform site. */
  readonly name = input<string | null>(null);

  protected readonly defaultColor = defaultPrimaryColor;
  protected readonly footerMaxLength = receiptFooterMaxLength;
  protected readonly lowContrast = errorMessage('low_contrast');

  protected readonly settings = signal<BrandingSettings | null>(null);
  protected readonly color = signal<string | null>(null);
  protected readonly layout = signal<BrandingLayout>(1);
  protected readonly density = signal<BrandingDensity>(1);
  protected readonly loginStyle = signal<LoginStyle>(1);
  protected readonly footer = signal('');
  protected readonly errors = signal<FieldErrors>({});
  protected readonly imageError = signal<Partial<Record<BrandingImage, string>>>({});
  protected readonly loadError = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly saved = signal(false);

  protected readonly readable = computed(() => {
    const color = this.color();
    return color === null || isReadable(color);
  });
  protected readonly previewColor = computed(() => this.color() ?? defaultPrimaryColor);
  protected readonly previewText = computed(() => textOn(this.previewColor()));
  protected readonly centreName = computed(() => this.name() ?? this.centres.centre()?.name ?? '');
  protected readonly logoUrl = computed(() => {
    const version = this.settings()?.effective.logoVersion;
    return version ? this.api.imageUrl(this.centreId(), 'logo', version) : null;
  });

  ngOnInit(): void {
    this.api.settings(this.centreId()).subscribe({
      next: (settings) => this.show(settings),
      error: (error: unknown) => this.loadError.set(readApiFailure(error).general),
    });
  }

  protected setColor(value: string | null): void {
    this.color.set(value ? value.toLowerCase() : null);
    this.saved.set(false);
  }

  protected save(): void {
    if (this.busy()) {
      return;
    }
    const input: BrandingInput = {
      primaryColor: this.color(),
      layout: this.layout(),
      density: this.density(),
      loginStyle: this.loginStyle(),
      receiptFooter: this.footer().trim() || null,
    };
    this.busy.set(true);
    this.errors.set({});
    this.saved.set(false);
    this.api.update(this.centreId(), input).subscribe({
      next: (settings) => {
        this.busy.set(false);
        this.show(settings);
        this.saved.set(true);
        this.applied();
      },
      error: (error: unknown) => {
        this.busy.set(false);
        const failure = readApiFailure(error);
        this.errors.set(failure.fields);
        this.loadError.set(failure.general);
      },
    });
  }

  protected upload(image: BrandingImage, box: HTMLInputElement): void {
    const file = box.files?.[0];
    box.value = '';
    if (!file || this.busy()) {
      return;
    }
    if (file.size > imageMaxBytes[image]) {
      this.imageError.set({ [image]: errorMessage('too_large') });
      return;
    }
    this.imageRequest(image, this.api.setImage(this.centreId(), image, file));
  }

  protected remove(image: BrandingImage): void {
    if (!this.busy()) {
      this.imageRequest(image, this.api.removeImage(this.centreId(), image));
    }
  }

  private imageRequest(
    image: BrandingImage,
    request: ReturnType<BrandingApi['removeImage']>,
  ): void {
    this.busy.set(true);
    this.imageError.set({});
    request.subscribe({
      next: (settings) => {
        this.busy.set(false);
        // Pictures change on their own; unsaved form choices stay as they are.
        this.settings.set(settings);
        if (settings.loginStyle !== 3 && this.loginStyle() === 3) {
          this.loginStyle.set(settings.loginStyle);
        }
        this.applied();
      },
      error: (error: unknown) => {
        this.busy.set(false);
        const failure = readApiFailure(error);
        const codes = Object.values(failure.fields).flat();
        this.imageError.set({ [image]: failure.general ?? codes.map(errorMessage).join(' ') });
      },
    });
  }

  private show(settings: BrandingSettings): void {
    this.settings.set(settings);
    this.color.set(settings.primaryColor);
    this.layout.set(settings.layout);
    this.density.set(settings.density);
    this.loginStyle.set(settings.loginStyle);
    this.footer.set(settings.receiptFooter ?? '');
  }

  /** On the centre's own site, reload the centre so the new look applies at once. */
  private applied(): void {
    if (this.centreId() === null) {
      this.centres.refresh().subscribe();
    }
  }
}
