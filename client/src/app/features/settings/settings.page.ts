import { Component, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { BrandingEditorComponent } from '../../shared/branding-editor';
import { CatalogEditorComponent } from './catalog-editor';
import { FeaturesEditorComponent } from '../../shared/features-editor';

@Component({
  selector: 'app-settings-page',
  imports: [RouterLink, BrandingEditorComponent, CatalogEditorComponent, FeaturesEditorComponent],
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
          (click)="current.set(tab.id)"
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
        @case ('catalog') {
          <app-catalog-editor kind="grades" />
          <app-catalog-editor kind="subjects" />
        }
      }
    </div>
  `,
})
export class SettingsPage {
  protected readonly tabs: { id: SettingsTab; label: string }[] = [
    { id: 'features', label: 'الميزات' },
    { id: 'branding', label: 'شكل السنتر' },
    { id: 'catalog', label: 'الصفوف والمواد' },
  ];
  protected readonly current = signal<SettingsTab>('features');
}

type SettingsTab = 'features' | 'branding' | 'catalog';
