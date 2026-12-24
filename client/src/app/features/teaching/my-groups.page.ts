import { Component, OnInit, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TeacherGroup, TeachingApi } from '../../core/api/teaching.api';
import { readApiFailure } from '../../shared/errors';
import { countOf } from '../../shared/format';
import { scheduleText } from '../groups/schedule-text';

/** The signed-in teacher's own groups: the teacher's home page. */
@Component({
  selector: 'app-my-groups-page',
  imports: [RouterLink],
  template: `
    <div class="page-header">
      <h1>مجموعاتي</h1>
    </div>

    @if (error(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    } @else if (loaded() && groups().length === 0) {
      <p class="status">لا توجد مجموعات مسجلة باسمك بعد. اسأل إدارة السنتر.</p>
    }

    <ul class="teacher-groups">
      @for (g of groups(); track g.id) {
        <li class="card" [attr.data-group]="g.id">
          <h2>
            <a [routerLink]="['/groups', g.id]">{{ g.name }}</a>
            @if (!g.isActive) {
              <span class="badge">مؤرشفة</span>
            }
          </h2>
          <p class="muted">{{ g.subjectName }} · {{ g.gradeName }}</p>
          <p>{{ schedule(g) || 'لم تحدد المواعيد بعد' }}</p>
          <p>{{ students(g.activeStudents) }}</p>
        </li>
      }
    </ul>
  `,
  styles: `
    .teacher-groups {
      list-style: none;
      padding: 0;
      margin: 0;
      display: grid;
      gap: 1rem;
      grid-template-columns: repeat(auto-fill, minmax(min(100%, 18rem), 1fr));
    }
    .teacher-groups h2 {
      margin-top: 0;
    }
    .teacher-groups p {
      margin: 0.25rem 0;
    }
  `,
})
export class MyGroupsPage implements OnInit {
  private readonly api = inject(TeachingApi);

  protected readonly groups = signal<TeacherGroup[]>([]);
  protected readonly loaded = signal(false);
  protected readonly error = signal<string | null>(null);

  ngOnInit(): void {
    this.api.groups().subscribe({
      next: (groups) => {
        // Active groups first; archived ones keep their history.
        this.groups.set([...groups].sort((a, b) => Number(b.isActive) - Number(a.isActive)));
        this.loaded.set(true);
      },
      error: (error: unknown) => this.error.set(readApiFailure(error).general),
    });
  }

  protected schedule(group: TeacherGroup): string {
    return scheduleText(group.schedules);
  }

  protected students(count: number): string {
    return count === 0 ? 'لا يوجد طلاب حاليًا' : countOf(count, 'students');
  }
}
