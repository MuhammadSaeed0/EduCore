import { CardLabelsDirective } from '../../shared/card-labels';
import { Component, OnInit, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { forkJoin } from 'rxjs';
import { AuthService } from '../../core/auth.service';
import { Permission } from '../../core/permissions';
import { CatalogApi } from '../../core/api/catalog.api';
import { GroupsApi } from '../../core/api/groups.api';
import { Grade, Group, GroupFilter, Subject, Teacher } from '../../core/api/models';
import { TeachersApi } from '../../core/api/teachers.api';
import { readApiFailure } from '../../shared/errors';
import { formatMoney } from '../../shared/format';
import { Seats } from '../../shared/seats';
import { scheduleText } from './schedule-text';

/** Groups of the centre, filtered by subject, grade and teacher. */
@Component({
  selector: 'app-groups-page',
  imports: [CardLabelsDirective, RouterLink, Seats],
  template: `
    <div class="page-header">
      <h1>المجموعات</h1>
      @if (auth.can(permission.groups)) {
        <a class="button" routerLink="/groups/new">مجموعة جديدة</a>
      }
    </div>

    <div class="toolbar">
      <label>
        المادة
        <select
          [value]="filter().subjectId ?? ''"
          (change)="setFilter('subjectId', $any($event.target).value)"
        >
          <option value="">الكل</option>
          @for (subject of subjects(); track subject.id) {
            <option [value]="subject.id">{{ subject.name }}</option>
          }
        </select>
      </label>
      <label>
        الصف
        <select
          [value]="filter().gradeId ?? ''"
          (change)="setFilter('gradeId', $any($event.target).value)"
        >
          <option value="">الكل</option>
          @for (grade of grades(); track grade.id) {
            <option [value]="grade.id">{{ grade.name }}</option>
          }
        </select>
      </label>
      <label>
        المدرس
        <select
          [value]="filter().teacherId ?? ''"
          (change)="setFilter('teacherId', $any($event.target).value)"
        >
          <option value="">الكل</option>
          @for (teacher of teachers(); track teacher.id) {
            <option [value]="teacher.id">{{ teacher.fullName }}</option>
          }
        </select>
      </label>
      <label class="toggle">
        <input type="checkbox" [checked]="filter().includeArchived" (change)="toggleArchived()" />
        عرض المؤرشفة
      </label>
    </div>

    @if (error(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }

    <table appCardLabels class="data">
      <thead>
        <tr>
          <th scope="col">المجموعة</th>
          <th scope="col">المادة</th>
          <th scope="col">الصف</th>
          <th scope="col">المدرس</th>
          <th scope="col">المواعيد</th>
          <th scope="col">الاشتراك الشهري</th>
          <th scope="col">الطلاب</th>
        </tr>
      </thead>
      <tbody>
        @for (group of groups(); track group.id) {
          <tr [class.archived]="!group.isActive">
            <td>
              <a [routerLink]="['/groups', group.id]">{{ group.name }}</a>
              @if (!group.isActive) {
                <span class="badge">مؤرشفة</span>
              }
            </td>
            <td>{{ group.subjectName }}</td>
            <td>{{ group.gradeName }}</td>
            <td>{{ group.teacherName }}</td>
            <td>{{ schedule(group) }}</td>
            <td>{{ money(group.monthlyFeePiasters) }}</td>
            <td><app-seats [group]="group" /></td>
          </tr>
        } @empty {
          <tr>
            <td colspan="7">لا توجد مجموعات.</td>
          </tr>
        }
      </tbody>
    </table>
  `,
})
export class GroupsPage implements OnInit {
  protected readonly auth = inject(AuthService);
  protected readonly permission = Permission;
  private readonly api = inject(GroupsApi);
  private readonly catalog = inject(CatalogApi);
  private readonly teachersApi = inject(TeachersApi);

  protected readonly groups = signal<Group[]>([]);
  protected readonly subjects = signal<Subject[]>([]);
  protected readonly grades = signal<Grade[]>([]);
  protected readonly teachers = signal<Teacher[]>([]);
  protected readonly filter = signal<GroupFilter>({ includeArchived: false });
  protected readonly error = signal<string | null>(null);

  ngOnInit(): void {
    forkJoin({
      subjects: this.catalog.subjects(),
      grades: this.catalog.grades(),
      teachers: this.teachersApi.list(),
    }).subscribe({
      next: ({ subjects, grades, teachers }) => {
        this.subjects.set(subjects);
        this.grades.set(grades);
        this.teachers.set(teachers);
      },
      error: (error: unknown) => this.error.set(readApiFailure(error).general),
    });
    this.load();
  }

  load(): void {
    this.api.list(this.filter()).subscribe({
      next: (groups) => this.groups.set(groups),
      error: (error: unknown) => this.error.set(readApiFailure(error).general),
    });
  }

  setFilter(key: 'subjectId' | 'gradeId' | 'teacherId', value: string): void {
    this.filter.update((f) => ({ ...f, [key]: value ? Number(value) : null }));
    this.load();
  }

  toggleArchived(): void {
    this.filter.update((f) => ({ ...f, includeArchived: !f.includeArchived }));
    this.load();
  }

  protected schedule(group: Group): string {
    return scheduleText(group.schedules);
  }

  protected money(piasters: number): string {
    return formatMoney(piasters);
  }
}
