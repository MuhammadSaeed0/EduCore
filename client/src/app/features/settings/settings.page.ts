import { Component, computed, inject, signal, viewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, ParamMap, RouterLink } from '@angular/router';
import { skip } from 'rxjs';
import { CentreService } from '../../core/centre.service';
import { Feature } from '../../core/features';
import { AlertSettingsEditorComponent } from './alert-settings-editor';
import { ReminderTemplateEditorComponent } from './reminder-template-editor';
import { SiblingDiscountEditorComponent } from './sibling-discount-editor';
import { BrandingEditorComponent } from '../../shared/branding-editor';
import { CatalogEditorComponent } from './catalog-editor';
import { DataExportComponent } from './data-export';
import { FeaturesEditorComponent } from '../../shared/features-editor';
import { LimitsEditorComponent } from '../../shared/limits-editor';
import { ConfirmService } from '../../shared/confirm';
import { HasUnsavedChanges } from '../../shared/unsaved-changes';

@Component({
  selector: 'app-settings-page',
  imports: [
    RouterLink,
    AlertSettingsEditorComponent,
    BrandingEditorComponent,
    CatalogEditorComponent,
    DataExportComponent,
    FeaturesEditorComponent,
    LimitsEditorComponent,
    ReminderTemplateEditorComponent,
    SiblingDiscountEditorComponent,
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
      @for (tab of tabs(); track tab.id) {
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
        @case ('reminders') {
          <app-reminder-template-editor />
        }
        @case ('siblings') {
          <app-sibling-discount-editor />
        }
        @case ('alerts') {
          <app-alert-settings-editor />
        }
        @case ('data') {
          <app-data-export />
        }
      }
    </div>
  `,
})
export class SettingsPage implements HasUnsavedChanges {
  private readonly confirm = inject(ConfirmService);
  private readonly centres = inject(CentreService);
  private readonly branding = viewChild(BrandingEditorComponent);
  private readonly reminders = viewChild(ReminderTemplateEditorComponent);
  private readonly siblings = viewChild(SiblingDiscountEditorComponent);
  private readonly alerts = viewChild(AlertSettingsEditorComponent);

  /** The WhatsApp reminder wording and the siblings discount belong to billing: hidden with it off, like the alerts. */
  protected readonly tabs = computed<{ id: SettingsTab; label: string }[]>(() => [
    { id: 'features', label: 'الميزات' },
    { id: 'branding', label: 'شكل السنتر' },
    { id: 'catalog', label: 'الصفوف والمواد' },
    ...(this.centres.hasFeature(Feature.billing)
      ? [
          { id: 'reminders' as const, label: 'رسالة واتساب' },
          { id: 'siblings' as const, label: 'خصم الإخوة' },
        ]
      : []),
    ...(this.centres.hasFeature(Feature.alerts)
      ? [{ id: 'alerts' as const, label: 'التنبيهات' }]
      : []),
    { id: 'limits', label: 'الحدود والاستخدام' },
    { id: 'data', label: 'نسخة من البيانات' },
  ]);
  private readonly route = inject(ActivatedRoute);
  /** `?tab=catalog` opens that section, e.g. from the setup checklist; an unknown or hidden tab is ignored. */
  protected readonly current = signal<SettingsTab>(
    this.tabNamed(this.route.snapshot.queryParamMap) ?? 'features',
  );

  constructor() {
    // A link to another section, e.g. from the bell, while this page is open.
    this.route.queryParamMap.pipe(skip(1), takeUntilDestroyed()).subscribe((params) => {
      const tab = this.tabNamed(params);
      if (tab) {
        void this.open(tab);
      }
    });
  }

  private tabNamed(params: ParamMap): SettingsTab | undefined {
    return this.tabs().find((t) => t.id === params.get('tab'))?.id;
  }

  hasUnsavedChanges(): boolean {
    return (
      (this.branding()?.hasUnsavedChanges() ?? false) ||
      (this.reminders()?.hasUnsavedChanges() ?? false) ||
      (this.siblings()?.hasUnsavedChanges() ?? false) ||
      (this.alerts()?.hasUnsavedChanges() ?? false)
    );
  }

  /** Leaving a tab drops its unsaved values, so ask first. */
  protected async open(tab: SettingsTab): Promise<void> {
    if (tab === this.current()) {
      return;
    }
    const what = this.tabs().find((t) => t.id === this.current())?.label;
    if (
      this.hasUnsavedChanges() &&
      !(await this.confirm.ask(
        `توجد تغييرات لم تحفظ في ${what}. الخروج بدون حفظ؟`,
        'خروج بدون حفظ',
      ))
    ) {
      return;
    }
    this.current.set(tab);
  }
}

type SettingsTab =
  'features' | 'branding' | 'catalog' | 'reminders' | 'siblings' | 'alerts' | 'limits' | 'data';
