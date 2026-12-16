import { Component, computed, input } from '@angular/core';
import { BrandingDensity, BrandingLayout, LoginStyle, centreInitial } from '../core/branding';

/**
 * A small copy of the app drawn with the real design tokens: the design's stylesheet through
 * data-theme, and the editor's unsaved values as inline custom properties on top. A hovered nav
 * item, a hovered row and a selected row are drawn on purpose so their colours can be checked.
 */
@Component({
  selector: 'app-branding-preview',
  template: `
    <div
      class="branding-preview"
      aria-hidden="true"
      [attr.data-theme]="theme()"
      [attr.style]="styles()"
    >
      @if (mode() === 'app') {
        <div class="mock-app" [class.top]="top()" [class.compact]="density() === 2">
          <div class="mock-bar">
            @if (logoUrl(); as logo) {
              <img class="logo" [src]="logo" alt="" />
            } @else {
              <span class="brand-mark">{{ initial() }}</span>
            }
            <strong>{{ name() }}</strong>
          </div>
          <div class="mock-body">
            <div class="mock-nav">
              <span>الرئيسية</span>
              <span class="active">الطلاب</span>
              <span class="hover">المجموعات</span>
              <span>المدفوعات</span>
            </div>
            <div class="mock-main">
              <div class="mock-title">
                <strong>الطلاب</strong>
                <span class="mock-button">طالب جديد</span>
              </div>
              <div class="mock-tabs">
                <span class="active">الكل</span>
                <span>المتأخرون</span>
              </div>
              <div class="mock-card">
                <small>المدفوع هذا الشهر</small>
                <strong>12٬450 ج.م</strong>
              </div>
              <div class="mock-table">
                <div class="mock-row head">
                  <span>الاسم</span>
                  <span>الصف</span>
                  <span>المبلغ</span>
                </div>
                @for (row of rows; track row.name) {
                  <div
                    class="mock-row"
                    [class.hover]="row.state === 'hover'"
                    [class.selected]="row.state === 'selected'"
                  >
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
            <strong>{{ name() }}</strong>
            <small>تسجيل الدخول</small>
            <span class="mock-input"></span>
            <span class="mock-input"></span>
            <span class="mock-button">دخول</span>
          </div>
        </div>
      }
    </div>
  `,
})
export class BrandingPreviewComponent {
  readonly theme = input.required<string>();
  /** Inline custom properties (see styleText and tokenVariables). */
  readonly styles = input('');
  readonly mode = input<'app' | 'login'>('app');
  readonly layout = input<BrandingLayout>(1);
  /** The design itself puts the menu on top. */
  readonly topDesign = input(false);
  readonly density = input<BrandingDensity>(1);
  readonly loginStyle = input<LoginStyle>(1);
  readonly logoUrl = input<string | null>(null);
  readonly loginImageUrl = input<string | null>(null);
  readonly name = input('');

  protected readonly top = computed(() => this.topDesign() || this.layout() === 2);
  protected readonly initial = computed(() => centreInitial(this.name()));
  protected readonly rows = [
    { name: 'مريم أحمد', grade: 'الثالث الثانوي', amount: '300 ج.م', state: '' },
    { name: 'يوسف خالد', grade: 'الثاني الثانوي', amount: '250 ج.م', state: 'hover' },
    { name: 'سلمى محمود', grade: 'الثالث الإعدادي', amount: '200 ج.م', state: 'selected' },
  ];
}
