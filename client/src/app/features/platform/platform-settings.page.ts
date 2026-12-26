import { Component, viewChild } from '@angular/core';
import { platformTitle } from '../../core/site';
import { BrandingEditorComponent } from '../../shared/branding-editor';
import { HasUnsavedChanges } from '../../shared/unsaved-changes';
import { BillingSettingsComponent } from './billing-settings';
import { PlatformBackupComponent } from './platform-backup';

/**
 * The platform site's own settings: its backups, what centres read about their subscription, and
 * its look. Platform super admins only (the route guard is a convenience; the API refuses everyone
 * else). Changing it never touches a centre's look.
 */
@Component({
  selector: 'app-platform-settings-page',
  imports: [BillingSettingsComponent, BrandingEditorComponent, PlatformBackupComponent],
  template: `
    <div class="page-header">
      <div>
        <h1>إعدادات المنصة</h1>
        <p class="subtitle">
          النسخة الاحتياطية، وإيصالات السناتر ورسالة التجديد، وشكل موقع إدارة المنصة. شكل كل سنتر
          يُضبط من صفحة السنتر نفسه.
        </p>
      </div>
    </div>
    <app-platform-backup />
    <app-billing-settings />
    <app-branding-editor [platform]="true" [name]="title" />
  `,
})
export class PlatformSettingsPage implements HasUnsavedChanges {
  private readonly editor = viewChild(BrandingEditorComponent);
  private readonly billing = viewChild(BillingSettingsComponent);
  protected readonly title = platformTitle;

  hasUnsavedChanges(): boolean {
    return (
      (this.editor()?.hasUnsavedChanges() ?? false) ||
      (this.billing()?.hasUnsavedChanges() ?? false)
    );
  }
}
