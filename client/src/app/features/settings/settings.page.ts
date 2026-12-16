import { Component, inject, signal, viewChild } from '@angular/core';
import { RouterLink } from '@angular/router';
import { BrandingEditorComponent } from '../../shared/branding-editor';
import { CatalogEditorComponent } from './catalog-editor';
import { FeaturesEditorComponent } from '../../shared/features-editor';
import { LimitsEditorComponent } from '../../shared/limits-editor';
import { ConfirmService } from '../../shared/confirm';
import { HasUnsavedChanges } from '../../shared/unsaved-changes';

@Component({
  selector: 'app-settings-page',
  imports: [
    RouterLink,
    BrandingEditorComponent,
    CatalogEditorComponent,
    FeaturesEditorComponent,
    LimitsEditorComponent,
  ],
  template: `
    <div class="page-header">
      <div>
        <h1>الإعدادات</h1>
        <p class="subtitle">
          حسابات المديرين والموظفين في صفحة <a routerLink="/staff">الحسابات</a>.
        </p>
      </div>
    </div>

    <div class="tabs" role="tablist" aria-label="أقسام الإعدادات">
      @for (tab of tabs; track tab.id) {
        <button
          type="button"
          role="tab"
          [id]="'tab-' + tab.id"
          [attr.aria-selected]="current() === tab.id"
          [attr.aria-controls]="'panel-' + tab.id"
          (click)="open(tab.id)"
        >
          {{ tab.label }}
        </button>
      }
    </div>

    <div
      class="settings-panel"
      role="tabpanel"
      [id]="'panel-' + current()"
      [attr.aria-labelledby]="'tab-' + current()"
    >
      @switch (current()) {
        @case ('features') {
          <app-features-editor />
        }
        @case ('branding') {
          <app-branding-editor />
        }
        @case ('limits') {
          <app-limits-editor />
        }
        @case ('catalog') {
          <app-catalog-editor kind="grades" />
          <app-catalog-editor kind="subjects" />
        }
      }
    </div>
  `,
})
export class SettingsPage implements HasUnsavedChanges {
  private readonly confirm = inject(ConfirmService);
  private readonly branding = viewChild(BrandingEditorComponent);

  protected readonly tabs: { id: SettingsTab; label: string }[] = [
    { id: 'features', label: 'الميزات' },
    { id: 'branding', label: 'شكل السنتر' },
    { id: 'catalog', label: 'الصفوف والمواد' },
    { id: 'limits', label: 'الحدود والاستخدام' },
  ];
  protected readonly current = signal<SettingsTab>('features');

  hasUnsavedChanges(): boolean {
    return this.branding()?.hasUnsavedChanges() ?? false;
  }

  /** Leaving the appearance tab drops its unsaved values, so ask first. */
  protected async open(tab: SettingsTab): Promise<void> {
    if (tab === this.current()) {
      return;
    }
    if (
      this.hasUnsavedChanges() &&
      !(await this.confirm.ask(
        'توجد تغييرات لم تحفظ في شكل السنتر. الخروج بدون حفظ؟',
        'خروج بدون حفظ',
      ))
    ) {
      return;
    }
    this.current.set(tab);
  }
}

type SettingsTab = 'features' | 'branding' | 'catalog' | 'limits';
