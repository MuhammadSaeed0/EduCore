import {
  Component,
  OnDestroy,
  OnInit,
  computed,
  effect,
  inject,
  input,
  signal,
} from '@angular/core';
import { Observable, firstValueFrom } from 'rxjs';
import {
  BrandingApi,
  BrandingImage,
  BrandingInput,
  BrandingSettings,
  BrandingTarget,
  ColorsInput,
  FontsInput,
  GeneralInput,
  ShapeInput,
  TextColorsInput,
  imageMaxBytes,
} from '../core/api/branding.api';
import { FeaturesApi } from '../core/api/features.api';
import {
  BrandingDensity,
  BrandingFont,
  BrandingLayout,
  BrandingShadow,
  BrandingTokens,
  LoginStyle,
  contrast,
  emptyTokens,
  isReadable,
  styleText,
  textOn,
  tokenVariables,
} from '../core/branding';
import { CentreService } from '../core/centre.service';
import { PlatformBrandingService } from '../core/platform-branding.service';
import { Feature } from '../core/features';
import { Theme, ThemeService, defaultThemeId, isThemeId, themes } from '../core/theme.service';
import { AppIconDrawer } from '../core/app-icons';
import { BrandingPreviewComponent } from './branding-preview';
import { FieldErrors, errorMessage, readApiFailure } from './errors';
import { FieldErrorsComponent } from './field-errors';
import { IconComponent } from './icon';

export const receiptFooterMaxLength = 150;

/** Ready colours, each readable on the card (null is the design's own colour). */
export const colourPresets: { name: string; color: string | null }[] = [
  { name: 'لون التصميم', color: null },
  { name: 'أخضر مزرق', color: '#0f766e' },
  { name: 'أخضر', color: '#15803d' },
  { name: 'خردلي', color: '#a16207' },
  { name: 'برتقالي محروق', color: '#9a3412' },
  { name: 'أحمر', color: '#b42318' },
  { name: 'نبيتي', color: '#7a1f5c' },
  { name: 'رمادي أزرق', color: '#334155' },
];

export type BrandingTab = 'colors' | 'text' | 'logo' | 'fonts' | 'shape' | 'general' | 'themes';

interface DesignsDraft {
  allowed: string[];
  default: string;
  switcher: boolean;
}

/** One draft per tab; each tab saves only its own. */
interface Drafts {
  colors: ColorsInput;
  text: TextColorsInput;
  fonts: FontsInput;
  shape: ShapeInput;
  general: GeneralInput;
  themes: DesignsDraft;
}

type TextField = keyof TextColorsInput;

const logoTypes = ['image/png', 'image/jpeg', 'image/webp'];

function draftsOf(s: BrandingSettings): Drafts {
  const t = s.tokens;
  return {
    colors: {
      primaryColor: s.primaryColor,
      primaryHoverColor: t.primaryHoverColor,
      accentColor: t.accentColor,
    },
    text: {
      textColor: t.textColor,
      mutedTextColor: t.mutedTextColor,
      pageColor: t.pageColor,
      cardColor: t.cardColor,
      borderColor: t.borderColor,
    },
    fonts: { font: t.font, fontSize: t.fontSize, lineHeight: t.lineHeight },
    shape: { radius: t.radius, density: s.density, shadow: t.shadow },
    general: { layout: s.layout, loginStyle: s.loginStyle, receiptFooter: s.receiptFooter ?? '' },
    themes: {
      allowed: [...s.themes.allowed],
      default: s.themes.default,
      switcher: s.themeSwitcherEnabled,
    },
  };
}

/** What the pages show while the centre's own look is off: the design, not the choices kept for later. */
const designAlone = (s: BrandingSettings): BrandingSettings => ({
  ...s,
  primaryColor: null,
  density: 1,
  tokens: emptyTokens,
  themes: { ...s.themes, default: defaultThemeId },
});

const same = (a: unknown, b: unknown) => JSON.stringify(a) === JSON.stringify(b);

/**
 * The sections that hold values of the centre's own on top of its design, each cleared: saved
 * with a new ready theme, they let the theme show as it was designed. Density is not part of a
 * theme, so it stays.
 */
function ownLookCleared(s: BrandingSettings): BrandingInput {
  const t = s.tokens;
  const cleared: BrandingInput = {};
  if (s.primaryColor || t.primaryHoverColor || t.accentColor) {
    cleared.colors = { primaryColor: null, primaryHoverColor: null, accentColor: null };
  }
  if (t.textColor || t.mutedTextColor || t.pageColor || t.cardColor || t.borderColor) {
    cleared.textColors = {
      textColor: null,
      mutedTextColor: null,
      pageColor: null,
      cardColor: null,
      borderColor: null,
    };
  }
  if (t.font != null || t.fontSize != null || t.lineHeight != null) {
    cleared.fonts = { font: null, fontSize: null, lineHeight: null };
  }
  if (t.radius != null || t.shadow != null) {
    cleared.shape = { radius: null, density: s.density, shadow: null };
  }
  return cleared;
}

/**
 * Edits a centre's look in tabs, each with its own save and the same live preview: the signed-in
 * manager's centre, or with `centreId` any centre on the platform site. It opens on the ready
 * themes: a manager picks among the themes the platform allows, the platform also sets which
 * those are. Unsaved values stay when switching tabs; the page asks before it is left with them.
 */
@Component({
  selector: 'app-branding-editor',
  imports: [FieldErrorsComponent, BrandingPreviewComponent, IconComponent],
  host: { '(window:beforeunload)': 'beforeUnload($event)' },
  template: `
    <section class="card branding-editor" aria-labelledby="branding-title">
      <h2 id="branding-title">شكل السنتر</h2>
      @if (loadError(); as message) {
        <p class="status error" role="alert">{{ message }}</p>
      }

      @if (settings(); as s) {
        @if (draft(); as d) {
          <div class="tabs branding-tabs" role="tablist" aria-label="أقسام الشكل">
            @for (tab of tabs(); track tab.id) {
              <button
                type="button"
                role="tab"
                [id]="'branding-tab-' + tab.id"
                [attr.aria-selected]="current() === tab.id"
                [attr.aria-controls]="'branding-panel-' + tab.id"
                [attr.tabindex]="current() === tab.id ? 0 : -1"
                (click)="current.set(tab.id)"
                (keydown)="moveTab($event)"
              >
                {{ tab.label }}
                @if (isDirty(tab.id)) {
                  <span class="dirty-dot" aria-hidden="true"></span>
                  <span class="visually-hidden">(غير محفوظ)</span>
                }
              </button>
            }
          </div>

          @if (!s.lookEnabled) {
            <p class="muted look-note">
              ألوان السنتر وخطوطه وتصميماته متاحة من الخطة المتوسطة، ما دامت ميزتها مفعلة.
            </p>
          }

          <div class="branding-grid">
            <div
              class="branding-controls"
              role="tabpanel"
              [id]="'branding-panel-' + current()"
              [attr.aria-labelledby]="'branding-tab-' + current()"
            >
              <!-- A view-only account sees every value; the lock disables every control in it. -->
              <fieldset class="branding-lock" [disabled]="readOnly()">
                @switch (current()) {
                  @case ('colors') {
                    <fieldset>
                      <legend>اللون الأساسي</legend>
                      <p class="muted">لون الأزرار والروابط والعنصر المختار في القائمة.</p>
                      <div class="swatches" role="group" aria-label="ألوان جاهزة">
                        @for (preset of presets; track preset.name) {
                          <button
                            type="button"
                            class="swatch"
                            [style.background]="preset.color ?? defaults().primary"
                            [attr.aria-label]="preset.name"
                            [attr.aria-pressed]="d.colors.primaryColor === preset.color"
                            [title]="preset.name"
                            (click)="setColor('primaryColor', preset.color)"
                          ></button>
                        }
                      </div>
                      <div class="color-custom">
                        <label for="brand-primary">لون آخر</label>
                        <input
                          id="brand-primary"
                          type="color"
                          [value]="d.colors.primaryColor ?? defaults().primary"
                          (input)="setColor('primaryColor', $any($event.target).value)"
                        />
                        <span dir="ltr" class="muted">{{
                          d.colors.primaryColor ?? defaults().primary
                        }}</span>
                        <button
                          type="button"
                          class="quiet"
                          aria-label="إرجاع اللون الأساسي للون التصميم"
                          [disabled]="d.colors.primaryColor === null"
                          (click)="setColor('primaryColor', null)"
                        >
                          الافتراضي
                        </button>
                      </div>
                      @if (d.colors.primaryColor && !isReadable(d.colors.primaryColor)) {
                        <p class="field-error" role="alert">{{ messages.lowContrast }}</p>
                      }
                      <app-field-errors [errors]="tabErrors()" field="primaryColor" />
                    </fieldset>

                    <fieldset>
                      <legend>لون الزر عند المرور عليه</legend>
                      <p class="muted">
                        بدونه يُحسب تلقائيًا أغمق قليلًا من اللون الأساسي. يحتاج لونًا أساسيًا.
                      </p>
                      <div class="color-custom">
                        <label for="brand-hover">اللون</label>
                        <input
                          id="brand-hover"
                          type="color"
                          [disabled]="d.colors.primaryColor === null"
                          [value]="d.colors.primaryHoverColor ?? autoHover()"
                          (input)="setColor('primaryHoverColor', $any($event.target).value)"
                        />
                        <span dir="ltr" class="muted">{{
                          d.colors.primaryHoverColor ?? autoHover()
                        }}</span>
                        <button
                          type="button"
                          class="quiet"
                          aria-label="إرجاع لون المرور للحساب التلقائي"
                          [disabled]="d.colors.primaryHoverColor === null"
                          (click)="setColor('primaryHoverColor', null)"
                        >
                          الافتراضي
                        </button>
                      </div>
                      @if (hoverUnreadable()) {
                        <p class="field-error" role="alert">
                          النص على الزر لن يُقرأ بوضوح على هذا اللون. اختر لونًا أقرب للون الأساسي.
                        </p>
                      }
                      <app-field-errors [errors]="tabErrors()" field="primaryHoverColor" />
                    </fieldset>

                    <fieldset>
                      <legend>لون التمييز</legend>
                      <p class="muted">علامة القسم الحالي في القائمة وخط التبويب المختار.</p>
                      <div class="color-custom">
                        <label for="brand-accent">اللون</label>
                        <input
                          id="brand-accent"
                          type="color"
                          [value]="
                            d.colors.accentColor ?? d.colors.primaryColor ?? defaults().primary
                          "
                          (input)="setColor('accentColor', $any($event.target).value)"
                        />
                        <span dir="ltr" class="muted">{{
                          d.colors.accentColor ?? 'لون الأساسي'
                        }}</span>
                        <button
                          type="button"
                          class="quiet"
                          aria-label="إرجاع لون التمييز للون الأساسي"
                          [disabled]="d.colors.accentColor === null"
                          (click)="setColor('accentColor', null)"
                        >
                          الافتراضي
                        </button>
                      </div>
                      @if (d.colors.accentColor && !isReadable(d.colors.accentColor)) {
                        <p class="field-error" role="alert">{{ messages.lowContrast }}</p>
                      }
                      <app-field-errors [errors]="tabErrors()" field="accentColor" />
                    </fieldset>
                  }

                  @case ('text') {
                    <p class="muted">
                      تُحفظ الألوان الخمسة معًا. بدونها تُستخدم ألوان التصميم «{{
                        previewTheme().nameAr
                      }}». الصفحة والبطاقات لا تكون بيضاء ناصعة، والنص لازم يُقرأ بوضوح عليهما.
                    </p>
                    <div class="token-grid">
                      @for (field of textFields; track field.key) {
                        <div class="token-field">
                          <label [for]="'brand-' + field.key">{{ field.label }}</label>
                          <div class="color-custom">
                            <input
                              [id]="'brand-' + field.key"
                              type="color"
                              [value]="d.text[field.key] ?? defaultText(field.key)"
                              (input)="setText(field.key, $any($event.target).value)"
                            />
                            <span dir="ltr" class="muted">{{
                              d.text[field.key] ?? defaultText(field.key)
                            }}</span>
                            <button
                              type="button"
                              class="quiet"
                              [attr.aria-label]="'إرجاع ' + field.label + ' للون التصميم'"
                              [disabled]="
                                (d.text[field.key] ?? defaultText(field.key)) ===
                                defaultText(field.key)
                              "
                              (click)="setText(field.key, defaultText(field.key))"
                            >
                              الافتراضي
                            </button>
                          </div>
                          <app-field-errors [errors]="tabErrors()" [field]="field.key" />
                        </div>
                      }
                    </div>
                    <div class="actions">
                      <button
                        type="button"
                        class="secondary"
                        [disabled]="d.text.textColor === null"
                        (click)="clearText()"
                      >
                        استخدام ألوان التصميم
                      </button>
                    </div>
                  }

                  @case ('logo') {
                    <fieldset>
                      <legend>الشعار</legend>
                      <p class="muted">
                        PNG أو JPEG أو WebP، حتى 200 كيلوبايت. يظل الشعار الحالي حتى تحفظ الجديد.
                      </p>
                      <div class="logo-surfaces">
                        <div class="logo-surface light">
                          <span class="muted">على خلفية فاتحة</span>
                          @if (stagedLogoUrl(); as logo) {
                            <img [src]="logo" alt="الشعار على خلفية فاتحة" />
                          } @else {
                            <span class="logo-empty">بدون شعار</span>
                          }
                        </div>
                        <div class="logo-surface dark">
                          <span>على خلفية غامقة</span>
                          @if (stagedLogoUrl(); as logo) {
                            <img [src]="logo" alt="الشعار على خلفية غامقة" />
                          } @else {
                            <span class="logo-empty">بدون شعار</span>
                          }
                        </div>
                      </div>
                      <div class="file-picker">
                        <input
                          id="brand-logo"
                          class="visually-hidden"
                          type="file"
                          accept="image/png,image/jpeg,image/webp"
                          [disabled]="busy()"
                          (change)="stageLogo($any($event.target))"
                        />
                        <label for="brand-logo" class="button secondary">
                          {{ s.hasLogo || logoStage()?.file ? 'تغيير الشعار' : 'اختيار شعار' }}
                        </label>
                        @if (s.hasLogo && !(logoStage() && !logoStage()!.file)) {
                          <button
                            type="button"
                            class="secondary"
                            [disabled]="busy()"
                            (click)="stageLogoRemoval()"
                          >
                            حذف الشعار
                          </button>
                        }
                        @if (logoStage()) {
                          <button type="button" class="quiet" (click)="clearLogoStage()">
                            تراجع
                          </button>
                        }
                      </div>
                      @if (imageError()['logo']; as message) {
                        <p class="field-error" role="alert">{{ message }}</p>
                      }
                    </fieldset>
                  }

                  @case ('fonts') {
                    <fieldset>
                      <legend>نوع الخط</legend>
                      <div class="options">
                        @for (option of fontOptions; track option.value) {
                          <label class="option">
                            <input
                              type="radio"
                              name="font"
                              [checked]="d.fonts.font === option.value"
                              (change)="patch('fonts', { font: option.value })"
                            />
                            <span
                              ><strong>{{ option.label }}</strong
                              ><small>{{ option.hint }}</small></span
                            >
                          </label>
                        }
                      </div>
                      <app-field-errors [errors]="tabErrors()" field="font" />
                    </fieldset>

                    <div class="range-field">
                      <label for="brand-font-size">حجم النص الأساسي</label>
                      <input
                        id="brand-font-size"
                        type="range"
                        min="13"
                        max="18"
                        step="1"
                        [value]="d.fonts.fontSize ?? defaults().fontSize"
                        (input)="patch('fonts', { fontSize: +$any($event.target).value })"
                      />
                      <output for="brand-font-size"
                        >{{ d.fonts.fontSize ?? defaults().fontSize }} px</output
                      >
                      <button
                        type="button"
                        class="quiet"
                        aria-label="إرجاع حجم النص لحجم التصميم"
                        [disabled]="d.fonts.fontSize === null"
                        (click)="patch('fonts', { fontSize: null })"
                      >
                        الافتراضي
                      </button>
                      <app-field-errors [errors]="tabErrors()" field="fontSize" />
                    </div>

                    <div class="range-field">
                      <label for="brand-line-height">المسافة بين السطور</label>
                      <input
                        id="brand-line-height"
                        type="range"
                        min="130"
                        max="190"
                        step="5"
                        [value]="d.fonts.lineHeight ?? defaults().lineHeight"
                        (input)="patch('fonts', { lineHeight: +$any($event.target).value })"
                      />
                      <output for="brand-line-height">{{
                        (d.fonts.lineHeight ?? defaults().lineHeight) / 100
                      }}</output>
                      <button
                        type="button"
                        class="quiet"
                        aria-label="إرجاع المسافة بين السطور لمسافة التصميم"
                        [disabled]="d.fonts.lineHeight === null"
                        (click)="patch('fonts', { lineHeight: null })"
                      >
                        الافتراضي
                      </button>
                      <app-field-errors [errors]="tabErrors()" field="lineHeight" />
                    </div>
                  }

                  @case ('shape') {
                    <div class="range-field">
                      <label for="brand-radius">استدارة الحواف</label>
                      <input
                        id="brand-radius"
                        type="range"
                        min="0"
                        max="16"
                        step="1"
                        [value]="d.shape.radius ?? defaults().radius"
                        (input)="patch('shape', { radius: +$any($event.target).value })"
                      />
                      <output for="brand-radius"
                        >{{ d.shape.radius ?? defaults().radius }} px</output
                      >
                      <button
                        type="button"
                        class="quiet"
                        aria-label="إرجاع استدارة الحواف لاستدارة التصميم"
                        [disabled]="d.shape.radius === null"
                        (click)="patch('shape', { radius: null })"
                      >
                        الافتراضي
                      </button>
                      <app-field-errors [errors]="tabErrors()" field="radius" />
                    </div>

                    <fieldset>
                      <legend>المسافات</legend>
                      <div class="options">
                        @for (option of densityOptions; track option.value) {
                          <label class="option">
                            <input
                              type="radio"
                              name="density"
                              [checked]="d.shape.density === option.value"
                              (change)="patch('shape', { density: option.value })"
                            />
                            <span
                              ><strong>{{ option.label }}</strong
                              ><small>{{ option.hint }}</small></span
                            >
                          </label>
                        }
                      </div>
                      <app-field-errors [errors]="tabErrors()" field="density" />
                    </fieldset>

                    <fieldset>
                      <legend>الظل</legend>
                      <div class="options">
                        @for (option of shadowOptions; track option.value) {
                          <label class="option">
                            <input
                              type="radio"
                              name="shadow"
                              [checked]="d.shape.shadow === option.value"
                              (change)="patch('shape', { shadow: option.value })"
                            />
                            <span
                              ><strong>{{ option.label }}</strong
                              ><small>{{ option.hint }}</small></span
                            >
                          </label>
                        }
                      </div>
                      <app-field-errors [errors]="tabErrors()" field="shadow" />
                    </fieldset>
                  }

                  @case ('general') {
                    <fieldset>
                      <legend>القائمة</legend>
                      <div class="options">
                        <label class="option">
                          <input
                            type="radio"
                            name="layout"
                            [checked]="d.general.layout === 1"
                            (change)="setLayout(1)"
                          />
                          <span><strong>جانبية</strong><small>القائمة بجانب الصفحة</small></span>
                        </label>
                        <label class="option">
                          <input
                            type="radio"
                            name="layout"
                            [checked]="d.general.layout === 2"
                            [disabled]="!s.advancedEnabled"
                            (change)="setLayout(2)"
                          />
                          <span><strong>علوية</strong><small>مساحة أعرض للجداول</small></span>
                        </label>
                      </div>
                      <app-field-errors [errors]="tabErrors()" field="layout" />
                    </fieldset>

                    <fieldset>
                      <legend>صفحة الدخول</legend>
                      <div class="options">
                        <label class="option">
                          <input
                            type="radio"
                            name="login-style"
                            [checked]="d.general.loginStyle === 1"
                            (change)="setLoginStyle(1)"
                          />
                          <span><strong>بسيطة</strong><small>خلفية هادئة</small></span>
                        </label>
                        <label class="option">
                          <input
                            type="radio"
                            name="login-style"
                            [checked]="d.general.loginStyle === 2"
                            (change)="setLoginStyle(2)"
                          />
                          <span><strong>شريط بلون السنتر</strong><small>أعلى الصفحة</small></span>
                        </label>
                        <label class="option">
                          <input
                            type="radio"
                            name="login-style"
                            [checked]="d.general.loginStyle === 3"
                            [disabled]="!s.advancedEnabled || !s.hasLoginImage"
                            (change)="setLoginStyle(3)"
                          />
                          <span><strong>صورة السنتر</strong><small>بجانب نموذج الدخول</small></span>
                        </label>
                      </div>
                      <app-field-errors [errors]="tabErrors()" field="loginStyle" />
                    </fieldset>

                    @if (!s.advancedEnabled) {
                      <p class="muted">
                        القائمة العلوية وصورة صفحة الدخول متاحتان مع ميزة "تخصيص الشكل المتقدم" في
                        الخطة الكاملة.
                      </p>
                    }

                    <div class="field">
                      <label for="brand-footer">سطر أسفل الإيصال</label>
                      <input
                        id="brand-footer"
                        [maxLength]="footerMaxLength"
                        [value]="d.general.receiptFooter ?? ''"
                        (input)="patch('general', { receiptFooter: $any($event.target).value })"
                        placeholder="مثال: شكرًا لثقتكم"
                      />
                      <app-field-errors [errors]="tabErrors()" field="receiptFooter" />
                    </div>

                    @if (s.advancedEnabled) {
                      <fieldset>
                        <legend>صورة صفحة الدخول</legend>
                        <p class="muted">
                          PNG أو JPEG أو WebP، حتى 1 ميجابايت. تُحفظ فور رفعها.
                          {{ s.hasLoginImage ? 'تم رفع صورة.' : 'لم يتم رفع صورة بعد.' }}
                        </p>
                        <div class="file-picker">
                          <input
                            id="brand-login-image"
                            class="visually-hidden"
                            type="file"
                            accept="image/png,image/jpeg,image/webp"
                            [disabled]="busy()"
                            (change)="uploadLoginImage($any($event.target))"
                          />
                          <label for="brand-login-image" class="button secondary">
                            {{ s.hasLoginImage ? 'تغيير الصورة' : 'اختيار صورة' }}
                          </label>
                          @if (s.hasLoginImage) {
                            <button
                              type="button"
                              class="secondary"
                              [disabled]="busy()"
                              (click)="removeLoginImage()"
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

                  @case ('themes') {
                    <p class="muted">
                      @if (platform()) {
                        اختر ثيمًا جاهزًا لموقع إدارة المنصة. لا يغيّر شكل أي سنتر.
                      } @else {
                        اختر ثيمًا جاهزًا للسنتر كله. تتغير المعاينة فورًا، ويُطبَّق على كل الصفحات بعد
                        الحفظ.
                      }
                    </p>

                    <div class="theme-grid ready-themes">
                      @for (theme of allThemes; track theme.id) {
                        <div
                          class="ready-theme"
                          [class.off]="!isAllowed(theme.id)"
                          [attr.data-design]="theme.id"
                        >
                          <button
                            type="button"
                            class="theme-option"
                            [attr.aria-pressed]="d.themes.default === theme.id"
                            [disabled]="!selectable(theme.id)"
                            (click)="chooseTheme(theme.id)"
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
                                <span class="tp-tiles"
                                  ><span></span><span></span><span></span
                                ></span>
                                <span class="tp-rows"><span></span><span></span><span></span></span>
                              </span>
                            </span>
                            <span class="theme-name">
                              <span>{{ theme.nameAr }}</span>
                              @if (d.themes.default === theme.id) {
                                <app-icon name="check" />
                              }
                            </span>
                            <span class="theme-desc">
                              @if (selectable(theme.id)) {
                                {{ theme.description }}
                              } @else {
                                غير متاح لسنترك حاليًا.
                              }
                            </span>
                          </button>
                          @if (setsAllowed()) {
                            <label class="check">
                              <input
                                type="checkbox"
                                [checked]="isAllowed(theme.id)"
                                [disabled]="d.themes.default === theme.id"
                                (change)="setAllowed(theme.id, $any($event.target).checked)"
                              />
                              متاح للسنتر
                            </label>
                          }
                        </div>
                      }
                    </div>
                    <app-field-errors [errors]="tabErrors()" field="allowedThemes" />
                    <app-field-errors [errors]="tabErrors()" field="defaultTheme" />

                    @if (offersKeepLook()) {
                      <label class="check keep-look">
                        <input
                          type="checkbox"
                          [checked]="keepLook()"
                          (change)="keepLook.set($any($event.target).checked)"
                        />
                        <span>
                          <strong>الاحتفاظ بألوان السنتر وخطوطه الحالية</strong>
                          <small class="muted">
                            بدونه يظهر الثيم كما صُمّم، وتعود الألوان والخطوط والحواف لقيم الثيم عند
                            الحفظ.
                          </small>
                        </span>
                      </label>
                    }

                    @if (setsAllowed()) {
                      <label class="switch-row">
                        <input
                          type="checkbox"
                          role="switch"
                          [checked]="d.themes.switcher"
                          (change)="patch('themes', { switcher: $any($event.target).checked })"
                        />
                        <span>
                          <strong>السماح لكل مستخدم باختيار ثيم لجهازه</strong>
                          <small class="muted">
                            @if (!d.themes.switcher) {
                              مغلق: كل مستخدمي السنتر يرون الثيم المختار.
                            } @else if (d.themes.allowed.length < 2) {
                              مفتوح، لكن زر الاختيار لن يظهر لأن ثيمًا واحدًا فقط متاح.
                            } @else {
                              مفتوح: يختار كل مستخدم من {{ d.themes.allowed.length }} ثيمات في
                              الصفحة الرئيسية، ويبدأ بالثيم المختار.
                            }
                          </small>
                        </span>
                      </label>
                    } @else if (!platform() && s.themeSwitcherEnabled) {
                      <p class="muted">
                        يمكن لكل مستخدم أيضًا اختيار ثيم آخر لجهازه من الصفحة الرئيسية، ويبدأ بالثيم
                        المختار هنا.
                      </p>
                    }
                  }
                }
              </fieldset>

              @if (savedTab() === current()) {
                <p class="status success" role="status">تم الحفظ.</p>
              }
              @if (tabGeneralError(); as message) {
                <p class="status error" role="alert">{{ message }}</p>
              }
              @if (!readOnly()) {
                <div class="actions save-row">
                  <button type="button" [disabled]="busy() || !isDirty(current())" (click)="save()">
                    {{ saveLabel() }}
                  </button>
                  @if (isDirty(current())) {
                    <button type="button" class="quiet" [disabled]="busy()" (click)="discard()">
                      إلغاء التغييرات
                    </button>
                    <span class="muted">توجد تغييرات لم تُحفظ في هذا القسم</span>
                  }
                </div>
              }
            </div>

            <div class="branding-side">
              <div class="preview-controls">
                <span class="muted">معاينة بتصميم «{{ previewTheme().nameAr }}»</span>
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
              </div>
              <app-branding-preview
                [theme]="previewTheme().id"
                [styles]="previewStyles()"
                [mode]="previewPage()"
                [layout]="d.general.layout"
                [topDesign]="previewTheme().layout === 'topnav'"
                [density]="d.shape.density"
                [loginStyle]="d.general.loginStyle"
                [logoUrl]="stagedLogoUrl()"
                [loginImageUrl]="loginImageUrl()"
                [name]="centreName()"
              />
            </div>
          </div>
        }
      }
    </section>
  `,
})
export class BrandingEditorComponent implements OnInit, OnDestroy {
  private readonly api = inject(BrandingApi);
  private readonly features = inject(FeaturesApi);
  private readonly centres = inject(CentreService);
  private readonly platformLook = inject(PlatformBrandingService);
  private readonly theme = inject(ThemeService);

  /** A centre on the platform site; leave out for the signed-in manager's own centre. */
  readonly centreId = input<number | null>(null);
  /** The name shown in the preview on the platform site. */
  readonly name = input<string | null>(null);
  /** The platform site's own look instead of a centre's (platform super admins only). */
  readonly platform = input(false);
  /** A view-only platform account: every tab shows its values, and nothing can be changed. */
  readonly readOnly = input(false);

  protected readonly target = computed((): BrandingTarget =>
    this.platform() ? 'platform' : this.centreId(),
  );
  /** The platform editing a centre: it also sets which themes the centre may use. */
  protected readonly setsAllowed = computed(() => !this.platform() && this.centreId() !== null);

  protected readonly footerMaxLength = receiptFooterMaxLength;
  protected readonly messages = { lowContrast: errorMessage('low_contrast') };
  protected readonly presets = colourPresets;
  protected readonly allThemes = themes;
  protected readonly isReadable = isReadable;
  protected readonly textFields: { key: TextField; label: string }[] = [
    { key: 'textColor', label: 'لون النص' },
    { key: 'mutedTextColor', label: 'لون النص الثانوي' },
    { key: 'pageColor', label: 'خلفية الصفحة' },
    { key: 'cardColor', label: 'خلفية البطاقات' },
    { key: 'borderColor', label: 'لون الحدود' },
  ];
  protected readonly fontOptions: { value: BrandingFont | null; label: string; hint: string }[] = [
    { value: null, label: 'خط التصميم', hint: 'كما اختاره التصميم' },
    { value: 1, label: 'IBM Plex Sans Arabic', hint: 'واضح ومتناسق في العربية' },
    { value: 2, label: 'خط الجهاز', hint: 'Segoe UI أو Tahoma' },
  ];
  protected readonly densityOptions: { value: BrandingDensity; label: string; hint: string }[] = [
    { value: 1, label: 'مريحة', hint: 'مسافات أوسع وقراءة أسهل' },
    { value: 2, label: 'مضغوطة', hint: 'صفوف أكثر في الشاشة' },
  ];
  protected readonly shadowOptions: {
    value: BrandingShadow | null;
    label: string;
    hint: string;
  }[] = [
    { value: null, label: 'ظل التصميم', hint: 'كما اختاره التصميم' },
    { value: 1, label: 'بدون', hint: 'حدود فقط' },
    { value: 2, label: 'خفيف', hint: 'بروز بسيط للبطاقات' },
    { value: 3, label: 'متوسط', hint: 'بروز أوضح' },
  ];

  protected readonly settings = signal<BrandingSettings | null>(null);
  protected readonly draft = signal<Drafts | null>(null);
  protected readonly current = signal<BrandingTab>('themes');
  /** Saving a new theme keeps the centre's own colours, fonts and corners instead of clearing them. */
  protected readonly keepLook = signal(false);
  protected readonly errors = signal<Partial<Record<BrandingTab, FieldErrors>>>({});
  protected readonly generalErrors = signal<Partial<Record<BrandingTab, string>>>({});
  protected readonly imageError = signal<Partial<Record<BrandingImage, string>>>({});
  protected readonly loadError = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly savedTab = signal<BrandingTab | null>(null);
  protected readonly previewPage = signal<'app' | 'login'>('app');
  /** A logo waiting for its save: a new file, or file null to remove the current one. */
  protected readonly logoStage = signal<{ file: File | null; url: string | null } | null>(null);

  protected readonly tabs = computed((): { id: BrandingTab; label: string }[] => {
    if (this.platform()) {
      // The platform site has no receipts, top navigation or centre sign-in styles.
      return [
        { id: 'themes', label: 'الثيمات الجاهزة' },
        { id: 'colors', label: 'الألوان الأساسية' },
        { id: 'text', label: 'ألوان النصوص والخلفيات' },
        { id: 'logo', label: 'الشعار' },
        { id: 'fonts', label: 'الخطوط' },
        { id: 'shape', label: 'الحواف والكثافة' },
      ];
    }
    if (this.settings()?.lookEnabled === false) {
      return [
        { id: 'logo', label: 'الشعار' },
        { id: 'general', label: 'التخطيط والدخول' },
      ];
    }
    return [
      { id: 'themes', label: 'الثيمات الجاهزة' },
      { id: 'colors', label: 'الألوان الأساسية' },
      { id: 'text', label: 'ألوان النصوص والخلفيات' },
      { id: 'logo', label: 'الشعار' },
      { id: 'fonts', label: 'الخطوط' },
      { id: 'shape', label: 'الشكل والحواف' },
      { id: 'general', label: 'التخطيط والدخول' },
    ];
  });

  private readonly saved = computed(() => {
    const s = this.settings();
    return s ? draftsOf(s) : null;
  });

  /** The design the preview and the "design's value" defaults come from: the centre's default. */
  protected readonly previewTheme = computed<Theme>(() => {
    const id = this.draft()?.themes.default ?? this.settings()?.themes.default;
    return themes.find((t) => t.id === (isThemeId(id) ? id : 'tabler'))!;
  });
  protected readonly defaults = computed(() => this.previewTheme().defaults);

  /** What saving the picked theme clears so it shows as designed (empty: nothing of the centre's own). */
  private readonly ownLook = computed(() => {
    const s = this.settings();
    return s ? ownLookCleared(s) : {};
  });
  /** A new theme is picked over a look with colours, fonts or corners of the centre's own. */
  protected readonly offersKeepLook = computed(() => {
    const d = this.draft();
    const s = this.settings();
    return (
      !!d && !!s && d.themes.default !== s.themes.default && Object.keys(this.ownLook()).length > 0
    );
  });
  /** The themes tab's save clears the centre's own look, and its preview shows the theme alone. */
  private readonly clearsLook = computed(() => this.offersKeepLook() && !this.keepLook());

  protected readonly tokens = computed<BrandingTokens | null>(() => {
    const d = this.draft();
    return d
      ? {
          primaryHoverColor: d.colors.primaryHoverColor,
          accentColor: d.colors.accentColor,
          ...d.text,
          ...d.fonts,
          radius: d.shape.radius,
          shadow: d.shape.shadow,
        }
      : null;
  });

  /**
   * The unsaved look as inline properties. The brand variables are reset first so the page's own
   * saved colour (set on <html>) does not show through when the draft has none. On the themes tab,
   * a theme that will clear the centre's own look is shown without it.
   */
  protected readonly previewStyles = computed(() => {
    const tokens = this.tokens();
    if (!tokens) {
      return '';
    }
    const themeAlone = this.current() === 'themes' && this.clearsLook();
    return styleText({
      '--brand-accent': 'initial',
      '--brand-accent-text': 'initial',
      '--brand-accent-hover': 'initial',
      '--brand-highlight': 'initial',
      ...(themeAlone ? {} : tokenVariables(tokens, this.draft()!.colors.primaryColor)),
    });
  });

  protected readonly autoHover = computed(() => {
    const primary = this.draft()?.colors.primaryColor;
    return primary ? darken(primary) : this.defaults().primaryHover;
  });

  protected readonly hoverUnreadable = computed(() => {
    const c = this.draft()?.colors;
    return (
      !!c?.primaryColor &&
      !!c.primaryHoverColor &&
      contrast(textOn(c.primaryColor), c.primaryHoverColor) < 4.5
    );
  });

  protected readonly tabErrors = computed(() => this.errors()[this.current()] ?? {});
  protected readonly tabGeneralError = computed(() => this.generalErrors()[this.current()] ?? null);

  protected readonly saveLabel = computed(() => {
    const label = this.tabs().find((t) => t.id === this.current())?.label ?? '';
    return `حفظ ${label}`;
  });

  protected readonly centreName = computed(() => this.name() ?? this.centres.centre()?.name ?? '');

  private readonly logoUrl = computed(() => {
    const version = this.settings()?.effective.logoVersion;
    return version ? this.api.imageUrl(this.target(), 'logo', version) : null;
  });
  /** The logo as it will look after saving: the staged file, nothing, or the current one. */
  protected readonly stagedLogoUrl = computed(() => {
    const stage = this.logoStage();
    return stage ? stage.url : this.logoUrl();
  });
  protected readonly loginImageUrl = computed(() => {
    const version = this.settings()?.effective.loginImageVersion;
    return version ? this.api.imageUrl(this.target(), 'login-image', version) : null;
  });

  private readonly iconDrawer = inject(AppIconDrawer);
  /** The logo version whose app icons were already tried here. */
  private iconsTriedFor: number | null = null;

  constructor() {
    // A new logo, or one from before the site could be installed, still needs its app icons.
    effect(() => {
      const s = this.settings();
      const version = s?.effective.logoVersion;
      if (s?.hasLogo && !s.hasAppIcons && version && !this.readOnly()) {
        void this.drawAppIcons(version);
      }
    });
  }

  /**
   * Draws and sends the installed app's icons. Quietly: they are not what the person is doing
   * here, and if it fails the app shows the centre's letter until the next visit tries again.
   */
  private async drawAppIcons(version: number): Promise<void> {
    if (this.iconsTriedFor === version) {
      return;
    }
    this.iconsTriedFor = version;
    try {
      const icons = await this.iconDrawer.draw(this.api.imageUrl(this.target(), 'logo', version));
      await firstValueFrom(this.api.setAppIcons(this.target(), version, icons));
      this.settings.update((s) =>
        s?.effective.logoVersion === version ? { ...s, hasAppIcons: true } : s,
      );
    } catch {
      // Tried again the next time the page is opened.
    }
  }

  ngOnInit(): void {
    this.api.settings(this.target()).subscribe({
      next: (settings) => this.show(settings),
      error: (error: unknown) => this.loadError.set(readApiFailure(error).general),
    });
  }

  ngOnDestroy(): void {
    this.revokeStagedLogo();
  }

  /** For the page's leave guard and the browser's own warning. */
  hasUnsavedChanges(): boolean {
    return this.tabs().some((t) => this.isDirty(t.id));
  }

  protected beforeUnload(event: BeforeUnloadEvent): void {
    if (this.hasUnsavedChanges()) {
      event.preventDefault();
    }
  }

  protected isDirty(tab: BrandingTab): boolean {
    if (tab === 'logo') {
      return this.logoStage() !== null;
    }
    const draft = this.draft();
    const saved = this.saved();
    return !!draft && !!saved && !same(draft[tab], saved[tab]);
  }

  /** Arrow keys move between tabs (left is "next" in a right-to-left row). */
  protected moveTab(event: KeyboardEvent): void {
    const step = event.key === 'ArrowLeft' ? 1 : event.key === 'ArrowRight' ? -1 : 0;
    if (!step) {
      return;
    }
    event.preventDefault();
    const tabs = this.tabs();
    const index = tabs.findIndex((t) => t.id === this.current());
    const next = tabs[(index + step + tabs.length) % tabs.length];
    this.current.set(next.id);
    (event.currentTarget as HTMLElement)?.parentElement
      ?.querySelector<HTMLElement>(`#branding-tab-${next.id}`)
      ?.focus();
  }

  protected patch<K extends keyof Drafts>(key: K, value: Partial<Drafts[K]>): void {
    this.draft.update((d) => (d ? { ...d, [key]: { ...d[key], ...value } } : d));
    this.savedTab.set(null);
  }

  protected setColor(field: keyof ColorsInput, value: string | null): void {
    const color = value ? value.toLowerCase() : null;
    this.patch('colors', {
      [field]: color,
      // A hover shade belongs to a centre colour; without one it goes too.
      ...(field === 'primaryColor' && color === null ? { primaryHoverColor: null } : {}),
    });
  }

  protected defaultText(field: TextField): string {
    const d = this.defaults();
    const map: Record<TextField, string> = {
      textColor: d.text,
      mutedTextColor: d.muted,
      pageColor: d.page,
      cardColor: d.card,
      borderColor: d.border,
    };
    return map[field];
  }

  /** The five colours go together: the first change fills the rest from the design. */
  protected setText(field: TextField, value: string): void {
    const text = this.draft()!.text;
    const filled = Object.fromEntries(
      this.textFields.map(({ key }) => [key, text[key] ?? this.defaultText(key)]),
    ) as unknown as TextColorsInput;
    this.patch('text', { ...filled, [field]: value.toLowerCase() });
  }

  protected clearText(): void {
    this.patch('text', {
      textColor: null,
      mutedTextColor: null,
      pageColor: null,
      cardColor: null,
      borderColor: null,
    });
  }

  protected setLayout(layout: BrandingLayout): void {
    this.patch('general', { layout });
    this.previewPage.set('app');
  }

  protected setLoginStyle(loginStyle: LoginStyle): void {
    this.patch('general', { loginStyle });
    this.previewPage.set('login');
  }

  protected isAllowed(id: string): boolean {
    return this.draft()?.themes.allowed.includes(id) ?? false;
  }

  /** The platform may pick any theme (for a centre, picking one makes it available); a manager, the allowed ones. */
  protected selectable(id: string): boolean {
    return this.platform() || this.setsAllowed() || this.isAllowed(id);
  }

  protected chooseTheme(id: string): void {
    const current = this.draft()?.themes;
    if (!current || !this.selectable(id)) {
      return;
    }
    const allowed =
      this.setsAllowed() && !current.allowed.includes(id)
        ? themes.map((t): string => t.id).filter((t) => t === id || current.allowed.includes(t))
        : current.allowed;
    this.patch('themes', { default: id, allowed });
  }

  /**
   * Allowed themes keep the list's order. The picked theme's box is disabled; should it be turned
   * off anyway, the pick moves to the first one left.
   */
  protected setAllowed(id: string, allowed: boolean): void {
    const current = this.draft()!.themes;
    const next = themes
      .map((t): string => t.id)
      .filter((t) => (t === id ? allowed : current.allowed.includes(t)));
    if (next.length === 0) {
      return;
    }
    this.patch('themes', {
      allowed: next,
      default: next.includes(current.default) ? current.default : next[0],
    });
  }

  protected discard(): void {
    const tab = this.current();
    if (tab === 'logo') {
      this.clearLogoStage();
      return;
    }
    const saved = this.saved();
    if (saved) {
      this.draft.update((d) => (d ? { ...d, [tab]: saved[tab] } : d));
    }
    if (tab === 'themes') {
      this.keepLook.set(false);
    }
    this.clearErrors(tab);
  }

  protected save(): void {
    const tab = this.current();
    const d = this.draft();
    if (this.busy() || !d || !this.isDirty(tab)) {
      return;
    }
    if (tab === 'logo') {
      this.saveLogo();
      return;
    }
    const input: BrandingInput = {};
    switch (tab) {
      case 'colors':
        input.colors = d.colors;
        break;
      case 'text':
        input.textColors = d.text;
        break;
      case 'fonts':
        input.fonts = d.fonts;
        break;
      case 'shape':
        input.shape = d.shape;
        break;
      case 'general':
        input.general = { ...d.general, receiptFooter: d.general.receiptFooter?.trim() || null };
        break;
      case 'themes':
        if (this.platform()) {
          // The platform site picks only its own theme; every theme stays available to it.
          input.themes = { allowed: themes.map((t): string => t.id), default: d.themes.default };
        } else if (this.setsAllowed()) {
          input.themes = { allowed: d.themes.allowed, default: d.themes.default };
        } else {
          // Which themes are allowed is the platform's to say; a manager sends the pick alone.
          input.themes = { default: d.themes.default };
        }
        if (this.clearsLook()) {
          Object.assign(input, this.ownLook());
        }
        break;
    }
    this.busy.set(true);
    this.clearErrors(tab);
    this.api.update(this.target(), input).subscribe({
      next: (settings) => {
        // Only the platform turns a centre's switcher on or off; its own site has none.
        if (
          tab === 'themes' &&
          this.setsAllowed() &&
          d.themes.switcher !== settings.themeSwitcherEnabled
        ) {
          this.saveSwitcher(d.themes.switcher);
          return;
        }
        this.done(tab, settings);
      },
      error: (error: unknown) => this.failed(tab, error),
    });
  }

  private saveSwitcher(enabled: boolean): void {
    this.features.set(Feature.themeSwitcher, enabled, this.centreId()).subscribe({
      next: () =>
        this.api.settings(this.target()).subscribe({
          next: (settings) => this.done('themes', settings),
          error: (error: unknown) => this.failed('themes', error),
        }),
      error: (error: unknown) => this.failed('themes', error),
    });
  }

  /**
   * The saved tab takes the server's answer, and so does every tab without unsaved values (a new
   * theme can clear their sections); the other tabs keep their unsaved values.
   */
  private done(tab: BrandingTab, settings: BrandingSettings): void {
    this.busy.set(false);
    const before = this.saved();
    this.settings.set(settings);
    const fresh = draftsOf(settings);
    this.draft.update((d) => {
      if (!d || !before) {
        return fresh;
      }
      const next: Record<string, unknown> = { ...d };
      for (const key of Object.keys(fresh) as (keyof Drafts)[]) {
        if (key === tab || same(d[key], before[key])) {
          next[key] = fresh[key];
        }
      }
      return next as unknown as Drafts;
    });
    if (tab === 'themes') {
      this.keepLook.set(false);
    }
    this.savedTab.set(tab);
    this.applied(tab);
  }

  private failed(tab: BrandingTab, error: unknown): void {
    this.busy.set(false);
    const failure = readApiFailure(error);
    this.errors.update((e) => ({ ...e, [tab]: failure.fields }));
    this.generalErrors.update((e) => ({ ...e, [tab]: failure.general ?? undefined }));
  }

  private clearErrors(tab: BrandingTab): void {
    this.errors.update((e) => ({ ...e, [tab]: {} }));
    this.generalErrors.update((e) => ({ ...e, [tab]: undefined }));
    this.savedTab.set(null);
  }

  protected stageLogo(box: HTMLInputElement): void {
    const file = box.files?.[0];
    box.value = '';
    if (!file) {
      return;
    }
    if (!logoTypes.includes(file.type)) {
      this.imageError.set({ logo: errorMessage('invalid_image') });
      return;
    }
    if (file.size > imageMaxBytes.logo) {
      this.imageError.set({ logo: errorMessage('too_large') });
      return;
    }
    this.imageError.set({});
    this.revokeStagedLogo();
    this.logoStage.set({ file, url: URL.createObjectURL(file) });
    this.savedTab.set(null);
  }

  protected stageLogoRemoval(): void {
    this.revokeStagedLogo();
    this.logoStage.set({ file: null, url: null });
    this.savedTab.set(null);
  }

  protected clearLogoStage(): void {
    this.revokeStagedLogo();
    this.logoStage.set(null);
    this.imageError.set({});
  }

  private saveLogo(): void {
    const stage = this.logoStage();
    if (!stage) {
      return;
    }
    const request = stage.file
      ? this.api.setImage(this.target(), 'logo', stage.file)
      : this.api.removeImage(this.target(), 'logo');
    this.imageRequest('logo', request, () => this.clearLogoStage());
  }

  protected uploadLoginImage(box: HTMLInputElement): void {
    const file = box.files?.[0];
    box.value = '';
    if (!file || this.busy()) {
      return;
    }
    if (file.size > imageMaxBytes['login-image']) {
      this.imageError.set({ 'login-image': errorMessage('too_large') });
      return;
    }
    this.imageRequest('login-image', this.api.setImage(this.target(), 'login-image', file));
  }

  protected removeLoginImage(): void {
    if (!this.busy()) {
      this.imageRequest('login-image', this.api.removeImage(this.target(), 'login-image'));
    }
  }

  private imageRequest(
    image: BrandingImage,
    request: Observable<BrandingSettings>,
    after?: () => void,
  ): void {
    this.busy.set(true);
    this.imageError.set({});
    request.subscribe({
      next: (settings) => {
        this.busy.set(false);
        // Pictures save on their own; unsaved values in the tabs stay as they are.
        this.settings.set(settings);
        if (settings.loginStyle !== 3 && this.draft()?.general.loginStyle === 3) {
          this.patch('general', { loginStyle: settings.loginStyle });
        }
        after?.();
        if (image === 'logo') {
          this.savedTab.set('logo');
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

  private revokeStagedLogo(): void {
    const url = this.logoStage()?.url;
    if (url) {
      URL.revokeObjectURL(url);
    }
  }

  private show(saved: BrandingSettings): void {
    const settings = saved.lookEnabled ? saved : designAlone(saved);
    this.settings.set(settings);
    this.draft.set(draftsOf(settings));
    if (!this.tabs().some((t) => t.id === this.current())) {
      this.current.set(this.tabs()[0].id);
    }
  }

  /** On the centre's own site, reload the centre so the new look applies at once. */
  private applied(tab?: BrandingTab): void {
    if (this.platform()) {
      this.platformLook.refresh();
    } else if (this.centreId() === null) {
      if (tab === 'themes') {
        // The new theme shows here at once, even over this browser's own pick from the home page.
        this.theme.forgetChoice();
      }
      this.centres.refresh().subscribe();
    }
  }
}

/** The automatic hover shade (branding.ts mixes 15% toward black). */
function darken(hex: string): string {
  const channel = (i: number) => Math.round(parseInt(hex.slice(i, i + 2), 16) * 0.85);
  return `#${[1, 3, 5].map((i) => channel(i).toString(16).padStart(2, '0')).join('')}`;
}
