import { Component, DestroyRef, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Subject, catchError, debounceTime, distinctUntilChanged, of, switchMap } from 'rxjs';
import { StudentListItem } from '../core/api/models';
import { StudentsApi } from '../core/api/students.api';

const resultLimit = 10;

/** Finds an active student by name or phone and reports the one picked. */
@Component({
  selector: 'app-student-picker',
  template: `
    <div class="picker">
      <label [for]="inputId()">{{ label() }}</label>
      <input
        [id]="inputId()"
        type="search"
        autocomplete="off"
        placeholder="اكتب اسم الطالب أو رقم الموبايل"
        [value]="term()"
        (input)="onInput($any($event.target).value)"
      />
      @if (term().trim()) {
        @if (results(); as list) {
          <ul class="picker-results" aria-live="polite">
            @for (student of list; track student.id) {
              <li>
                <button
                  type="button"
                  class="picker-option"
                  [disabled]="excluded(student.id)"
                  (click)="pick(student)"
                >
                  <span>{{ student.fullName }}</span>
                  <span class="muted">{{ student.gradeName }}</span>
                  <span class="muted" dir="ltr">{{ student.phone }}</span>
                  @if (excluded(student.id)) {
                    <span class="badge">مسجل بالفعل</span>
                  }
                </button>
              </li>
            } @empty {
              <li class="muted">لا يوجد طلاب بهذا البحث.</li>
            }
          </ul>
        }
      }
    </div>
  `,
})
export class StudentPickerComponent {
  readonly label = input('بحث عن طالب');
  readonly inputId = input('student-picker');
  /** Students that cannot be picked (e.g. already in the group). */
  readonly excludeIds = input<number[]>([]);
  readonly picked = output<StudentListItem>();

  private readonly api = inject(StudentsApi);
  private readonly terms = new Subject<string>();

  protected readonly term = signal('');
  protected readonly results = signal<StudentListItem[] | null>(null);

  constructor() {
    this.terms
      .pipe(
        debounceTime(300),
        distinctUntilChanged(),
        switchMap((term) =>
          term.trim()
            ? this.api
                .list({ search: term, pageSize: resultLimit })
                .pipe(catchError(() => of(null)))
            : of(null),
        ),
        takeUntilDestroyed(inject(DestroyRef)),
      )
      .subscribe((page) => this.results.set(page?.items ?? null));
  }

  protected onInput(value: string): void {
    this.term.set(value);
    this.terms.next(value);
  }

  protected excluded(id: number): boolean {
    return this.excludeIds().includes(id);
  }

  protected pick(student: StudentListItem): void {
    this.picked.emit(student);
    this.term.set('');
    this.results.set(null);
    this.terms.next('');
  }
}
