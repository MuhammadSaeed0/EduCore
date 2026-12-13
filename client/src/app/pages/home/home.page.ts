import { Component, OnInit, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { AuthService } from '../../core/auth.service';
import { GroupsApi } from '../../core/api/groups.api';
import { StudentsApi } from '../../core/api/students.api';
import { TeachersApi } from '../../core/api/teachers.api';

/** Landing page after sign-in: a greeting, a few counts and quick links. */
@Component({
  selector: 'app-home-page',
  imports: [RouterLink],
  template: `
    @let user = auth.user();
    <h1>أهلًا، {{ user?.fullName }}</h1>

    <div class="stats">
      <a class="stat card" routerLink="/students">
        <span class="stat-value">{{ students() ?? '—' }}</span>
        <span class="stat-label">طالب نشط</span>
      </a>
      <a class="stat card" routerLink="/groups">
        <span class="stat-value">{{ groups() ?? '—' }}</span>
        <span class="stat-label">مجموعة نشطة</span>
      </a>
      <a class="stat card" routerLink="/teachers">
        <span class="stat-value">{{ teachers() ?? '—' }}</span>
        <span class="stat-label">مدرس</span>
      </a>
    </div>
  `,
})
export class HomePage implements OnInit {
  protected readonly auth = inject(AuthService);
  private readonly groupsApi = inject(GroupsApi);
  private readonly teachersApi = inject(TeachersApi);
  private readonly studentsApi = inject(StudentsApi);

  protected readonly students = signal<number | null>(null);
  protected readonly groups = signal<number | null>(null);
  protected readonly teachers = signal<number | null>(null);

  ngOnInit(): void {
    this.studentsApi
      .list({ pageSize: 1 })
      .subscribe({ next: (page) => this.students.set(page.total), error: () => undefined });
    this.groupsApi
      .list()
      .subscribe({ next: (list) => this.groups.set(list.length), error: () => undefined });
    this.teachersApi
      .list()
      .subscribe({ next: (list) => this.teachers.set(list.length), error: () => undefined });
  }
}
