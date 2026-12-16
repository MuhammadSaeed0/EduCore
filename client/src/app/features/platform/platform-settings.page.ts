import { Component, viewChild } from '@angular/core';
import { platformTitle } from '../../core/site';
import { BrandingEditorComponent } from '../../shared/branding-editor';
import { HasUnsavedChanges } from '../../shared/unsaved-changes';

/**
 * The platform site's own settings: its look. Platform super admins only (the route guard is a
 * convenience; the API refuses everyone else). Changing it never touches a centre's look.
 */
@Component({
  selector: 'app-platform-settings-page',
  imports: [BrandingEditorComponent],
  template: `
    <div class="page-header">
      <div>
        <h1>إعدادات المنصة</h1>
        <p class="subtitle">شكل موقع إدارة المنصة. شكل كل سنتر يُضبط من صفحة السنتر نفسه.</p>
      </div>
    </div>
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
