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
  centreInitial,
  defaultPrimaryColor,
  isReadable,
  paletteOf,
  textOn,
} from '../core/branding';
import { CentreService } from '../core/centre.service';
import { FieldErrors, errorMessage, readApiFailure } from './errors';
import { FieldErrorsComponent } from './field-errors';

export const receiptFooterMaxLength = 150;

/** Ready colours, each readable on the page (null is the app's default colour). */
export const colourPresets: { name: string; color: string | null }[] = [
  { name: 'الأزرق الافتراضي', color: null },
  { name: 'أخضر مزرق', color: '#0f766e' },
  { name: 'أخضر', color: '#15803d' },
  { name: 'خردلي', color: '#a16207' },
  { name: 'برتقالي محروق', color: '#9a3412' },
  { name: 'أحمر', color: '#b42318' },
  { name: 'نبيتي', color: '#7a1f5c' },
  { name: 'رمادي أزرق', color: '#334155' },
];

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
        <div class="branding-grid">
          <div class="branding-controls">
            <fieldset>
              <legend>اللون الأساسي</legend>
              <div class="swatches" role="group" aria-label="ألوان جاهزة">
                @for (preset of presets; track preset.name) {
                  <button
                    type="button"
                    class="swatch"
                    [style.background]="preset.color ?? defaultColor"
                    [attr.aria-label]="preset.name"
                    [attr.aria-pressed]="color() === preset.color"
                    [title]="preset.name"
                    (click)="setColor(preset.color)"
                  ></button>
                }
              </div>
              <div class="color-custom">
                <label for="brand-color">لون آخر</label>
                <input
                  id="brand-color"
                  type="color"
                  [value]="color() ?? defaultColor"
                  (input)="setColor($any($event.target).value)"
                />
                <span dir="ltr" class="muted">{{ color() ?? defaultColor }}</span>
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
              <div class="options">
                <label class="option">
                  <input
                    type="radio"
                    name="density"
                    [checked]="density() === 1"
                    (change)="density.set(1)"
                  />
                  <span><strong>مريحة</strong><small>مسافات أوسع وقراءة أسهل</small></span>
                </label>
                <label class="option">
                  <input
                    type="radio"
                    name="density"
                    [checked]="density() === 2"
                    (change)="density.set(2)"
                  />
                  <span><strong>مضغوطة</strong><small>صفوف أكثر في الشاشة</small></span>
                </label>
              </div>
              <app-field-errors [errors]="errors()" field="density" />
            </fieldset>

            <fieldset>
              <legend>القائمة</legend>
              <div class="options">
                <label class="option">
                  <input
                    type="radio"
                    name="layout"
                    [checked]="layout() === 1"
                    (change)="layout.set(1)"
                  />
                  <span><strong>جانبية</strong><small>القائمة بجانب الصفحة</small></span>
                </label>
                <label class="option">
                  <input
                    type="radio"
                    name="layout"
                    [checked]="layout() === 2"
                    [disabled]="!s.advancedEnabled"
                    (change)="layout.set(2)"
                  />
                  <span><strong>علوية</strong><small>مساحة أعرض للجداول</small></span>
                </label>
              </div>
              <app-field-errors [errors]="errors()" field="layout" />
            </fieldset>

            <fieldset>
              <legend>صفحة الدخول</legend>
              <div class="options">
                <label class="option">
                  <input
                    type="radio"
                    name="login-style"
                    [checked]="loginStyle() === 1"
                    (change)="setLoginStyle(1)"
                  />
                  <span><strong>بسيطة</strong><small>خلفية هادئة</small></span>
                </label>
                <label class="option">
                  <input
                    type="radio"
                    name="login-style"
                    [checked]="loginStyle() === 2"
                    (change)="setLoginStyle(2)"
                  />
                  <span><strong>شريط بلون السنتر</strong><small>أعلى الصفحة</small></span>
                </label>
                <label class="option">
                  <input
                    type="radio"
                    name="login-style"
                    [checked]="loginStyle() === 3"
                    [disabled]="!s.advancedEnabled || !s.hasLoginImage"
                    (change)="setLoginStyle(3)"
                  />
                  <span><strong>صورة السنتر</strong><small>بجانب نموذج الدخول</small></span>
                </label>
              </div>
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
              @if (dirty()) {
                <span class="muted">توجد تغييرات لم تُحفظ بعد</span>
              }
            </div>

            <div class="branding-images">
              <h3>الصور</h3>
              <p class="muted">تُحفظ الصور فور رفعها، بدون زر الحفظ.</p>

              <fieldset>
                <legend>الشعار</legend>
                <p class="muted">PNG أو JPEG أو WebP، حتى 200 كيلوبايت.</p>
                <div class="file-picker">
                  @if (logoUrl(); as logo) {
                    <img class="logo" [src]="logo" alt="الشعار الحالي" />
                  }
                  <input
                    id="brand-logo"
                    class="visually-hidden"
                    type="file"
                    accept="image/png,image/jpeg,image/webp"
                    [disabled]="busy()"
                    (change)="upload('logo', $any($event.target))"
                  />
                  <label for="brand-logo" class="button secondary">
                    {{ s.hasLogo ? 'تغيير الشعار' : 'اختيار شعار' }}
                  </label>
                  @if (s.hasLogo) {
                    <button
                      type="button"
                      class="secondary"
                      [disabled]="busy()"
                      (click)="remove('logo')"
                    >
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
                  <div class="file-picker">
                    <input
                      id="brand-login-image"
                      class="visually-hidden"
                      type="file"
                      accept="image/png,image/jpeg,image/webp"
                      [disabled]="busy()"
                      (change)="upload('login-image', $any($event.target))"
                    />
                    <label for="brand-login-image" class="button secondary">
                      {{ s.hasLoginImage ? 'تغيير الصورة' : 'اختيار صورة' }}
                    </label>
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
            </div>
          </div>

          <div class="branding-side">
            <div class="preview-controls">
              <div class="segmented" role="group" aria-label="ماذا تعرض المعاينة">
                <button
                  type="button"
                  [attr.aria-pressed]="previewPage() === 'app'"
                  (click)="previewPage.set('app')"
                >
                  التطبيق
                </button>
                <button
                  type="button"
                  [attr.aria-pressed]="previewPage() === 'login'"
                  (click)="previewPage.set('login')"
                >
                  صفحة الدخول
                </button>
              </div>
              <div class="segmented" role="group" aria-label="وضع الشاشة في المعاينة">
                <button
                  type="button"
                  [attr.aria-pressed]="previewTheme() === 'light'"
                  (click)="previewTheme.set('light')"
                >
                  فاتح
                </button>
                <button
                  type="button"
                  [attr.aria-pressed]="previewTheme() === 'dark'"
                  (click)="previewTheme.set('dark')"
                >
                  غامق
                </button>
              </div>
            </div>

            <div
              class="branding-preview"
              aria-hidden="true"
              [attr.data-scheme]="previewTheme()"
              [style.--preview-accent]="previewColor()"
              [style.--preview-text]="previewText()"
            >
              @if (previewPage() === 'app') {
                <div
                  class="mock-app"
                  [class.top]="layout() === 2"
                  [class.compact]="density() === 2"
                >
                  <div class="mock-bar">
                    @if (logoUrl(); as logo) {
                      <img class="logo" [src]="logo" alt="" />
                    } @else {
                      <span class="brand-mark">{{ initial() }}</span>
                    }
                    <strong>{{ centreName() }}</strong>
                  </div>
                  <div class="mock-body">
                    <div class="mock-nav">
                      <span>الرئيسية</span>
                      <span class="active">الطلاب</span>
                      <span>المجموعات</span>
                      <span>المدفوعات</span>
                    </div>
                    <div class="mock-main">
                      <div class="mock-title">
                        <strong>الطلاب</strong>
                        <span class="mock-button">طالب جديد</span>
                      </div>
                      <div class="mock-table">
                        @for (row of sampleRows; track row.name) {
                          <div class="mock-row">
                            <span class="mock-link">{{ row.name }}</span>
                            <span>{{ row.grade }}</span>
                            <span>{{ row.amount }}</span>
                          </div>
                        }
                      </div>
                    </div>
                  </div>
                </div>
              } @else {
                <div class="mock-login" [attr.data-style]="loginStyle()">
                  @if (loginStyle() === 3) {
                    @if (loginImageUrl(); as picture) {
                      <img class="mock-picture" [src]="picture" alt="" />
                    } @else {
                      <span class="mock-picture"></span>
                    }
                  }
                  <div class="mock-login-card">
                    @if (logoUrl(); as logo) {
                      <img class="mock-logo" [src]="logo" alt="" />
                    }
                    <strong>{{ centreName() }}</strong>
                    <small>تسجيل الدخول</small>
                    <span class="mock-input"></span>
                    <span class="mock-input"></span>
                    <span class="mock-button">دخول</span>
                  </div>
                </div>
              }
            </div>
          </div>
        </div>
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
  protected readonly previewPage = signal<'app' | 'login'>('app');
  protected readonly previewTheme = signal<'light' | 'dark'>('light');
  protected readonly presets = colourPresets;
  protected readonly sampleRows = [
    { name: 'مريم أحمد', grade: 'الثالث الثانوي', amount: '300 ج.م' },
    { name: 'يوسف خالد', grade: 'الثاني الثانوي', amount: '250 ج.م' },
    { name: 'سلمى محمود', grade: 'الثالث الإعدادي', amount: '200 ج.م' },
  ];

  protected readonly readable = computed(() => {
    const color = this.color();
    return color === null || isReadable(color);
  });
  /** The colour as the page will show it: the server's lighter shade on dark screens. */
  private readonly palette = computed(() => paletteOf(this.color() ?? defaultPrimaryColor));
  protected readonly previewColor = computed(() =>
    this.previewTheme() === 'dark' ? this.palette().primaryDark : this.palette().primary,
  );
  protected readonly previewText = computed(() =>
    this.previewTheme() === 'dark' ? this.palette().primaryDarkText : textOn(this.previewColor()),
  );
  protected readonly initial = computed(() => centreInitial(this.centreName()));
  protected readonly loginImageUrl = computed(() => {
    const version = this.settings()?.effective.loginImageVersion;
    return version ? this.api.imageUrl(this.centreId(), 'login-image', version) : null;
  });
  /** Whether the form differs from what is saved (pictures save on their own). */
  protected readonly dirty = computed(() => {
    const s = this.settings();
    return (
      s !== null &&
      (s.primaryColor !== this.color() ||
        s.layout !== this.layout() ||
        s.density !== this.density() ||
        s.loginStyle !== this.loginStyle() ||
        (s.receiptFooter ?? '') !== this.footer().trim())
    );
  });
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

  protected setLoginStyle(style: LoginStyle): void {
    this.loginStyle.set(style);
    this.previewPage.set('login');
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
