import { Component } from '@angular/core';
import { RouterLink } from '@angular/router';
import { BrandingEditorComponent } from '../../shared/branding-editor';
import { CatalogEditorComponent } from './catalog-editor';
import { FeaturesEditorComponent } from '../../shared/features-editor';

@Component({
  selector: 'app-settings-page',
  imports: [RouterLink, BrandingEditorComponent, CatalogEditorComponent, FeaturesEditorComponent],
  template: `
    <h1>الإعدادات</h1>
    <p class="muted">حسابات المديرين والموظفين في صفحة <a routerLink="/staff">الحسابات</a>.</p>
    <app-features-editor />
    <app-branding-editor />
    <app-catalog-editor kind="grades" />
    <app-catalog-editor kind="subjects" />
  `,
})
export class SettingsPage {}
