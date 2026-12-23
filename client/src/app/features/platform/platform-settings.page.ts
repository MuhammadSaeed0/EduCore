import { Component, viewChild } from '@angular/core';
import { platformTitle } from '../../core/site';
import { BrandingEditorComponent } from '../../shared/branding-editor';
import { HasUnsavedChanges } from '../../shared/unsaved-changes';
import { PlatformBackupComponent } from './platform-backup';

/**
 * The platform site's own settings: its backups and its look. Platform super admins only (the route guard is a
 * convenience; the API refuses everyone else). Changing it never touches a centre's look.
 */
@Component({
  selector: 'app-platform-settings-page',
  imports: [BrandingEditorComponent, PlatformBackupComponent],
  template: `
    <div class="page-header">
      <div>
        <h1>إعدادات المنصة</h1>
        <p class="subtitle">
          النسخة الاحتياطية وشكل موقع إدارة المنصة. شكل كل سنتر يُضبط من صفحة السنتر نفسه.
        </p>
      </div>
    </div>
    <app-platform-backup />
    <app-branding-editor [platform]="true" [name]="title" />
  `,
})
export class PlatformSettingsPage implements HasUnsavedChanges {
  private readonly editor = viewChild(BrandingEditorComponent);
  protected readonly title = platformTitle;

  hasUnsavedChanges(): boolean {
    return this.editor()?.hasUnsavedChanges() ?? false;
  }
}
