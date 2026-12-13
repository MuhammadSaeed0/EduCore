import { Component, OnInit, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { AuthService } from '../../core/auth.service';
import { GroupsApi } from '../../core/api/groups.api';
import { Enrollment, Group } from '../../core/api/models';
import { ConfirmService } from '../../shared/confirm';
import { readApiFailure } from '../../shared/errors';
import { formatMoney } from '../../shared/format';
import { scheduleText } from './schedule-text';

/** One group: its details, schedule and enrolled students. */
@Component({
  selector: 'app-group-detail-page',
  imports: [RouterLink],
  template: `
    <p><a routerLink="/groups">العودة إلى المجموعات</a></p>

    @if (error(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }

    @if (group(); as g) {
      <div class="page-header">
        <h1>
          {{ g.name }}
          @if (!g.isActive) {
            <span class="badge">مؤرشفة</span>
          }
        </h1>
        @if (auth.isManager()) {
          <div class="actions">
            <a class="button" [routerLink]="['/groups', g.id, 'edit']">تعديل</a>
            <button type="button" class="secondary" (click)="toggleActive(g)">
              {{ g.isActive ? 'أرشفة' : 'استرجاع' }}
            </button>
          </div>
        }
      </div>

      <section class="card">
        <dl class="details">
          <dt>المادة</dt>
          <dd>{{ g.subjectName }}</dd>
          <dt>الصف</dt>
          <dd>{{ g.gradeName }}</dd>
          <dt>المدرس</dt>
          <dd>{{ g.teacherName }}</dd>
          <dt>الاشتراك الشهري</dt>
          <dd>{{ money(g.monthlyFeePiasters) }}</dd>
          <dt>المواعيد</dt>
          <dd>{{ schedule(g) || 'لم تحدد بعد' }}</dd>
          <dt>عدد الطلاب الحاليين</dt>
          <dd>{{ g.activeStudents }}</dd>
        </dl>
      </section>

      <section class="card" aria-labelledby="students-title">
        <h2 id="students-title">الطلاب</h2>
        <label class="toggle">
          <input type="checkbox" [checked]="includeEnded()" (change)="toggleEnded()" />
          عرض من غادروا المجموعة
        </label>
        <table class="data">
          <thead>
            <tr>
              <th scope="col">الطالب</th>
              <th scope="col">الموبايل</th>
              <th scope="col">تاريخ التسجيل</th>
              <th scope="col">تاريخ المغادرة</th>
            </tr>
          </thead>
          <tbody>
            @for (e of enrollments(); track e.id) {
              <tr [class.archived]="e.leftOn !== null">
                <td>{{ e.studentName }}</td>
                <td dir="ltr">{{ e.studentPhone }}</td>
                <td dir="ltr">{{ e.enrolledOn }}</td>
                <td dir="ltr">{{ e.leftOn ?? '—' }}</td>
              </tr>
            } @empty {
              <tr>
                <td colspan="4">لا يوجد طلاب في هذه المجموعة.</td>
              </tr>
            }
          </tbody>
        </table>
      </section>
    }
  `,
})
export class GroupDetailPage implements OnInit {
  protected readonly auth = inject(AuthService);
  private readonly api = inject(GroupsApi);
  private readonly confirm = inject(ConfirmService);
  private readonly id = Number(inject(ActivatedRoute).snapshot.paramMap.get('id'));

  protected readonly group = signal<Group | null>(null);
  protected readonly enrollments = signal<Enrollment[]>([]);
  protected readonly includeEnded = signal(false);
  protected readonly error = signal<string | null>(null);

  ngOnInit(): void {
    this.api.get(this.id).subscribe({
      next: (group) => this.group.set(group),
      error: (error: unknown) => this.error.set(readApiFailure(error).general),
    });
    this.loadEnrollments();
  }

  loadEnrollments(): void {
    this.api.enrollments(this.id, this.includeEnded()).subscribe({
      next: (items) => this.enrollments.set(items),
      error: () => this.enrollments.set([]),
    });
  }

  toggleEnded(): void {
    this.includeEnded.set(!this.includeEnded());
    this.loadEnrollments();
  }

  async toggleActive(group: Group): Promise<void> {
    if (group.isActive && !(await this.confirm.ask(`أرشفة المجموعة "${group.name}"؟`, 'أرشفة'))) {
      return;
    }
    this.api.setActive(group.id, !group.isActive).subscribe({
      next: (updated) => this.group.set(updated),
      error: (error: unknown) => this.error.set(readApiFailure(error).general),
    });
  }

  protected schedule(group: Group): string {
    return scheduleText(group.schedules);
  }

  protected money(piasters: number): string {
    return formatMoney(piasters);
  }
}
