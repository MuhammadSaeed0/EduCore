import { CardLabelsDirective } from '../../shared/card-labels';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import {
  ExamSummary,
  ExamsApi,
  examTitleMaxLength,
  formatScore,
  parseScore,
} from '../../core/api/exams.api';
import { GroupsApi } from '../../core/api/groups.api';
import { AuthService } from '../../core/auth.service';
import { Permission } from '../../core/permissions';
import { Group } from '../../core/api/models';
import { Clock } from '../../shared/clock';
import { FieldErrors, readApiFailure } from '../../shared/errors';
import { FieldErrorsComponent } from '../../shared/field-errors';
import { formatDate } from '../../shared/format';
import { DateInput } from '../../shared/date-input';

/** The centre's exams, newest first, by group; set up a new one and go to its marks sheet. */
@Component({
  selector: 'app-exams-page',
  imports: [CardLabelsDirective, DateInput, RouterLink, FieldErrorsComponent],
  template: `
    <div class="page-header">
      <h1>الامتحانات</h1>
    </div>

    @if (canAdd()) {
      <section class="card" aria-labelledby="new-exam-title">
        <h2 id="new-exam-title">امتحان جديد</h2>
        <form class="form-grid" (submit)="$event.preventDefault(); create()">
          <div class="field">
            <label for="exam-group">المجموعة</label>
            <select
              id="exam-group"
              [value]="formGroup()"
              (change)="formGroup.set($any($event.target).value)"
            >
              <option value="">اختر المجموعة</option>
              @for (g of groups(); track g.id) {
                <option [value]="g.id" [selected]="'' + g.id === formGroup()">{{ g.name }}</option>
              }
            </select>
            <app-field-errors [errors]="errors()" field="groupId" />
          </div>
          <div class="field">
            <label for="exam-title">اسم الامتحان</label>
            <input
              id="exam-title"
              [maxLength]="titleMaxLength"
              [value]="title()"
              (input)="title.set($any($event.target).value)"
              placeholder="مثال: امتحان الباب الأول"
            />
            <app-field-errors [errors]="errors()" field="title" />
          </div>
          <div class="field">
            <label for="exam-date">التاريخ</label>
            <app-date-input
              inputId="exam-date"
              [value]="heldOn()"
              (valueChange)="heldOn.set($event)"
            />
            <app-field-errors [errors]="errors()" field="heldOn" />
          </div>
          <div class="field">
            <label for="exam-max">الدرجة النهائية</label>
            <input
              id="exam-max"
              class="amount"
              inputmode="decimal"
              [value]="maxScore()"
              (input)="maxScore.set($any($event.target).value)"
            />
            <app-field-errors [errors]="errors()" field="maxScore" />
          </div>
          @if (formError(); as message) {
            <p class="status error" role="alert">{{ message }}</p>
          }
          <div class="actions">
            <button type="submit" [disabled]="busy()">إضافة الامتحان</button>
          </div>
        </form>
      </section>
    }

    <section class="card" aria-labelledby="exams-title">
      <h2 id="exams-title">الامتحانات المسجلة</h2>
      <div class="toolbar">
        <label>
          المجموعة
          <select
            id="exams-filter"
            [value]="filter()"
            (change)="setFilter($any($event.target).value)"
          >
            <option value="">كل المجموعات</option>
            @for (g of groups(); track g.id) {
              <option [value]="g.id" [selected]="'' + g.id === filter()">{{ g.name }}</option>
            }
          </select>
        </label>
      </div>
      @if (listError(); as message) {
        <p class="status error" role="alert">{{ message }}</p>
      } @else if (exams().length === 0) {
        <p class="status">لا توجد امتحانات بعد.</p>
      } @else {
        <table appCardLabels class="data exams">
          <thead>
            <tr>
              <th scope="col">الامتحان</th>
              <th scope="col">المجموعة</th>
              <th scope="col">التاريخ</th>
              <th scope="col">الدرجة النهائية</th>
              <th scope="col">حضر</th>
              <th scope="col">غاب</th>
              <th scope="col">المتوسط</th>
            </tr>
          </thead>
          <tbody>
            @for (e of exams(); track e.id) {
              <tr [attr.data-exam]="e.id">
                <td>
                  <a [routerLink]="['/exams', e.id]">{{ e.title }}</a>
                </td>
                <td>{{ e.groupName }}</td>
                <td dir="ltr">{{ formatDate(e.heldOn) }}</td>
                <td>{{ formatScore(e.maxScore) }}</td>
                <td>{{ e.sat }}</td>
                <td>{{ e.absent }}</td>
                <td>{{ e.average === null ? '—' : formatScore(e.average) }}</td>
              </tr>
            }
          </tbody>
        </table>
      }
    </section>
  `,
})
export class ExamsPage implements OnInit {
  private readonly api = inject(ExamsApi);
  private readonly groupsApi = inject(GroupsApi);
  private readonly router = inject(Router);
  private readonly auth = inject(AuthService);
  /** `?group=` opens the list on one group, and picks it for a new exam. */
  private readonly startGroup = inject(ActivatedRoute).snapshot.queryParamMap.get('group') ?? '';

  /** Adding an exam needs the exams permission; everyone can read the list. */
  protected readonly canAdd = computed(
    () => this.auth.can(Permission.exams) || this.auth.isTeacher(),
  );
  protected readonly titleMaxLength = examTitleMaxLength;
  protected readonly formatDate = formatDate;
  protected readonly formatScore = formatScore;

  protected readonly groups = signal<Group[]>([]);
  protected readonly exams = signal<ExamSummary[]>([]);
  protected readonly filter = signal(this.startGroup);
  protected readonly listError = signal<string | null>(null);

  protected readonly formGroup = signal(this.startGroup);
  protected readonly title = signal('');
  protected readonly heldOn = signal(inject(Clock).today());
  protected readonly maxScore = signal('20');
  protected readonly errors = signal<FieldErrors>({});
  protected readonly formError = signal<string | null>(null);
  protected readonly busy = signal(false);

  ngOnInit(): void {
    this.groupsApi.list().subscribe({
      next: (groups) => this.groups.set(groups),
      error: (error: unknown) => this.listError.set(readApiFailure(error).general),
    });
    this.load();
  }

  protected setFilter(value: string): void {
    this.filter.set(value);
    this.load();
  }

  protected create(): void {
    if (this.busy()) {
      return;
    }
    const maxScore = parseScore(this.maxScore());
    if (maxScore === null || maxScore <= 0) {
      this.errors.set({ maxScore: ['out_of_range'] });
      return;
    }
    this.errors.set({});
    this.formError.set(null);
    this.busy.set(true);
    this.api
      .create({
        groupId: this.formGroup() ? Number(this.formGroup()) : null,
        title: this.title().trim(),
        heldOn: this.heldOn(),
        maxScore,
      })
      .subscribe({
        next: (exam) => {
          this.busy.set(false);
          void this.router.navigate(['/exams', exam.id]);
        },
        error: (error: unknown) => {
          this.busy.set(false);
          const failure = readApiFailure(error);
          this.errors.set(failure.fields);
          this.formError.set(failure.general);
        },
      });
  }

  private load(): void {
    this.listError.set(null);
    this.api.list(this.filter() ? Number(this.filter()) : null).subscribe({
      next: (page) => this.exams.set(page.items),
      error: (error: unknown) => this.listError.set(readApiFailure(error).general),
    });
  }
}
