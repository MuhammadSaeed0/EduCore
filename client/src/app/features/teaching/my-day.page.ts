import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Schedule } from '../../core/api/models';
import { TeacherGroup, TeachingApi } from '../../core/api/teaching.api';
import { Clock, weekdayOf } from '../../shared/clock';
import { readApiFailure } from '../../shared/errors';
import { formatLongDate, formatTime } from '../../shared/format';

interface Meeting {
  group: TeacherGroup;
  slot: Schedule;
}

/** Attendance for the teacher: today's meetings first, then any other group for a make-up session. */
@Component({
  selector: 'app-my-day-page',
  imports: [RouterLink],
  template: `
    <div class="page-header">
      <h1>الحضور</h1>
    </div>
    <p class="muted">{{ longDate }}</p>

    @if (error(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }

    <section class="card" aria-labelledby="today-title">
      <h2 id="today-title">حصص اليوم</h2>
      @if (loaded() && meetings().length === 0) {
        <p class="status">لا توجد حصص لمجموعاتك اليوم.</p>
      }
      <ul class="meetings">
        @for (m of meetings(); track m.group.id + '-' + m.slot.startTime) {
          <li [attr.data-group]="m.group.id">
            <span>
              <strong>{{ m.group.name }}</strong>
              <span class="muted" dir="ltr"
                >{{ time(m.slot.startTime) }} - {{ time(m.slot.endTime) }}</span
              >
            </span>
            <a class="button" [routerLink]="['/groups', m.group.id, 'attendance', today]"
              >تسجيل الحضور</a
            >
          </li>
        }
      </ul>
    </section>

    @if (others().length) {
      <section class="card" aria-labelledby="others-title">
        <h2 id="others-title">مجموعات أخرى</h2>
        <p class="muted">لحصة تعويضية اليوم، أو لمراجعة حصة سابقة.</p>
        <ul class="meetings">
          @for (g of others(); track g.id) {
            <li [attr.data-group]="g.id">
              <strong>{{ g.name }}</strong>
              <a class="button secondary" [routerLink]="['/groups', g.id, 'attendance', today]"
                >فتح كشف اليوم</a
              >
            </li>
          }
        </ul>
      </section>
    }
  `,
  styles: `
    .meetings {
      list-style: none;
      padding: 0;
      margin: 0;
    }
    .meetings li {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      justify-content: space-between;
      gap: 0.5rem 1rem;
      padding: 0.75rem 0;
      border-bottom: 1px solid var(--border);
    }
    .meetings li:last-child {
      border-bottom: 0;
    }
    .meetings li > span {
      display: flex;
      flex-direction: column;
      gap: 0.125rem;
    }
  `,
})
export class MyDayPage implements OnInit {
  private readonly api = inject(TeachingApi);

  protected readonly today = inject(Clock).today();
  protected readonly longDate = formatLongDate(this.today);
  private readonly groups = signal<TeacherGroup[]>([]);
  protected readonly loaded = signal(false);
  protected readonly error = signal<string | null>(null);

  /** Today's meetings of active groups, earliest first. */
  protected readonly meetings = computed<Meeting[]>(() => {
    const day = weekdayOf(this.today);
    return this.groups()
      .filter((g) => g.isActive)
      .flatMap((group) =>
        group.schedules.filter((s) => s.day === day).map((slot) => ({ group, slot })),
      )
      .sort((a, b) => a.slot.startTime.localeCompare(b.slot.startTime));
  });

  protected readonly others = computed(() => {
    const meeting = new Set(this.meetings().map((m) => m.group.id));
    return this.groups().filter((g) => g.isActive && !meeting.has(g.id));
  });

  ngOnInit(): void {
    this.api.groups().subscribe({
      next: (groups) => {
        this.groups.set(groups);
        this.loaded.set(true);
      },
      error: (error: unknown) => this.error.set(readApiFailure(error).general),
    });
  }

  protected time(value: string): string {
    return formatTime(value);
  }
}
