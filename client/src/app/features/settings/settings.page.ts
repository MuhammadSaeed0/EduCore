import { Component, OnInit, inject, signal } from '@angular/core';
import { StaffUser } from '../../core/api/models';
import { UsersApi } from '../../core/api/users.api';
import { readApiFailure } from '../../shared/errors';
import { roleName } from '../../shared/format';
import { BrandingEditorComponent } from '../../shared/branding-editor';
import { CatalogEditorComponent } from './catalog-editor';
import { FeaturesEditorComponent } from './features-editor';

@Component({
  selector: 'app-settings-page',
  imports: [BrandingEditorComponent, CatalogEditorComponent, FeaturesEditorComponent],
  template: `
    <h1>الإعدادات</h1>
    <app-features-editor />
    <app-branding-editor />
    <app-catalog-editor kind="grades" />
    <app-catalog-editor kind="subjects" />

    <section class="card" aria-labelledby="users-title">
      <h2 id="users-title">مستخدمو السنتر</h2>
      @if (usersError(); as message) {
        <p class="status error" role="alert">{{ message }}</p>
      }
      <table class="data">
        <thead>
          <tr>
            <th scope="col">الاسم</th>
            <th scope="col">الدخول</th>
            <th scope="col">الصلاحية</th>
            <th scope="col">الحالة</th>
          </tr>
        </thead>
        <tbody>
          @for (user of users(); track user.id) {
            <tr>
              <td>{{ user.fullName }}</td>
              <td dir="ltr">{{ user.email ?? user.phone }}</td>
              <td>{{ roles(user.roles) }}</td>
              <td>{{ user.isActive ? 'نشط' : 'موقوف' }}</td>
            </tr>
          }
        </tbody>
      </table>
    </section>
  `,
})
export class SettingsPage implements OnInit {
  private readonly usersApi = inject(UsersApi);

  protected readonly users = signal<StaffUser[]>([]);
  protected readonly usersError = signal<string | null>(null);

  ngOnInit(): void {
    this.usersApi.list().subscribe({
      next: (users) => this.users.set(users),
      error: (error: unknown) => this.usersError.set(readApiFailure(error).general),
    });
  }

  protected roles(roles: string[]): string {
    return roles.map(roleName).join('، ');
  }
}
