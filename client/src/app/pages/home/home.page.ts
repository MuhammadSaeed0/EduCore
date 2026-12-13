import { HttpClient } from '@angular/common/http';
import { Component, OnInit, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { AuthService } from '../../core/auth.service';

interface UserListItem {
  id: number;
  fullName: string;
  email: string | null;
  phone: string | null;
  roles: string[];
  isActive: boolean;
}

const roleLabels: Record<string, string> = {
  Manager: 'مدير',
  Employee: 'موظف',
  PlatformAdmin: 'مدير المنصة',
};

@Component({
  selector: 'app-home-page',
  template: `
    @let user = auth.user();
    @if (user) {
      <section class="card">
        <p class="welcome">أهلًا، {{ user.fullName }}</p>
        <p class="muted">الصلاحية: {{ roles(user.roles) }}</p>
        <button type="button" (click)="logout()">تسجيل الخروج</button>
      </section>

      @if (users(); as list) {
        <section class="card">
          <h2>مستخدمو السنتر</h2>
          <table>
            <thead>
              <tr>
                <th scope="col">الاسم</th>
                <th scope="col">الدخول</th>
                <th scope="col">الصلاحية</th>
              </tr>
            </thead>
            <tbody>
              @for (item of list; track item.id) {
                <tr>
                  <td>{{ item.fullName }}</td>
                  <td dir="ltr">{{ item.email ?? item.phone }}</td>
                  <td>{{ roles(item.roles) }}</td>
                </tr>
              }
            </tbody>
          </table>
        </section>
      }
    }
  `,
})
export class HomePage implements OnInit {
  protected readonly auth = inject(AuthService);
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);

  protected readonly users = signal<UserListItem[] | null>(null);

  ngOnInit(): void {
    if (this.auth.isManager()) {
      this.http.get<UserListItem[]>('/api/users').subscribe({
        next: (list) => this.users.set(list),
        error: () => this.users.set(null),
      });
    }
  }

  protected roles(roles: string[]): string {
    return roles.map((role) => roleLabels[role] ?? role).join('، ');
  }

  logout(): void {
    this.auth.logout().subscribe(() => void this.router.navigateByUrl('/login'));
  }
}
