import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { AuthService } from '../../core/auth.service';
import { CentreService } from '../../core/centre.service';
import { Feature } from '../../core/features';
import { GroupsApi } from '../../core/api/groups.api';
import { Group, Schedule } from '../../core/api/models';
import { StudentsApi } from '../../core/api/students.api';
import { TeachersApi } from '../../core/api/teachers.api';
import { Clock, weekdayOf } from '../../shared/clock';
import { formatTime } from '../../shared/format';

/** Landing page after sign-in: a greeting, a few counts, quick links and today's groups. */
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

    <section class="card" aria-labelledby="today-title">
      <h2 id="today-title">مجموعات اليوم</h2>
      <table class="data">
        <thead>
          <tr>
            <th scope="col">المجموعة</th>
            <th scope="col">الموعد</th>
            <th scope="col"><span class="visually-hidden">إجراءات</span></th>
          </tr>
        </thead>
        <tbody>
          @for (item of todayGroups(); track item.group.id + '-' + item.slot.startTime) {
            <tr>
              <td>
                <a [routerLink]="['/groups', item.group.id]">{{ item.group.name }}</a>
              </td>
              <td>{{ time(item.slot.startTime) }} - {{ time(item.slot.endTime) }}</td>
              <td class="row-actions">
                @if (attendanceOn()) {
                  <a class="button" [routerLink]="['/groups', item.group.id, 'attendance', today]">
                    تسجيل الحضور
                  </a>
                }
              </td>
            </tr>
          } @empty {
            <tr>
              <td colspan="3">{{ groupList() === null ? '…' : 'لا توجد مجموعات اليوم.' }}</td>
            </tr>
          }
        </tbody>
      </table>
    </section>
  `,
})
export class HomePage implements OnInit {
  protected readonly auth = inject(AuthService);
  private readonly groupsApi = inject(GroupsApi);
  private readonly teachersApi = inject(TeachersApi);
  private readonly studentsApi = inject(StudentsApi);
  private readonly centres = inject(CentreService);
  protected readonly attendanceOn = computed(() => this.centres.hasFeature(Feature.attendance));

  protected readonly students = signal<number | null>(null);
  protected readonly groups = signal<number | null>(null);
  protected readonly teachers = signal<number | null>(null);
  protected readonly today = inject(Clock).today();
  protected readonly groupList = signal<Group[] | null>(null);

  /** Active groups meeting today, in order of their start time. */
  protected readonly todayGroups = computed(() => {
    const day = weekdayOf(this.today);
    return (this.groupList() ?? [])
      .flatMap((group) =>
        group.schedules.filter((s) => s.day === day).map((slot) => ({ group, slot })),
      )
      .sort((a, b) => a.slot.startTime.localeCompare(b.slot.startTime));
  });

  ngOnInit(): void {
    this.studentsApi
      .list({ pageSize: 1 })
      .subscribe({ next: (page) => this.students.set(page.total), error: () => undefined });
    this.groupsApi.list().subscribe({
      next: (list) => {
        this.groups.set(list.length);
        this.groupList.set(list);
      },
      error: () => this.groupList.set([]),
    });
    this.teachersApi
      .list()
      .subscribe({ next: (list) => this.teachers.set(list.length), error: () => undefined });
  }

  protected time(value: Schedule['startTime']): string {
    return formatTime(value);
  }
}
