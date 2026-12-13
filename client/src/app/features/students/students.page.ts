import { Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { Subject, catchError, debounceTime, distinctUntilChanged, map, of, switchMap } from 'rxjs';
import { CatalogApi } from '../../core/api/catalog.api';
import { GroupsApi } from '../../core/api/groups.api';
import { Grade, Group, PagedResult, StudentListItem, StudentQuery } from '../../core/api/models';
import { StudentsApi } from '../../core/api/students.api';
import { readApiFailure } from '../../shared/errors';

const pageSize = 50;

type Loaded =
  { ok: true; page: PagedResult<StudentListItem> } | { ok: false; message: string | null };

/** Students of the centre: search, filters and pages, all done by the server. */
@Component({
  selector: 'app-students-page',
  imports: [RouterLink],
  template: `
    <div class="page-header">
      <h1>الطلاب</h1>
      <a class="button" routerLink="/students/new">طالب جديد</a>
    </div>

    <div class="toolbar">
      <label class="search">
        <span class="visually-hidden">بحث</span>
        <input
          type="search"
          placeholder="بحث بالاسم أو موبايل الطالب أو ولي الأمر"
          [value]="searchText()"
          (input)="onSearch($any($event.target).value)"
        />
      </label>
      <label>
        الصف
        <select
          [value]="query().gradeId ?? ''"
          (change)="setFilter('gradeId', $any($event.target).value)"
        >
          <option value="">الكل</option>
          @for (grade of grades(); track grade.id) {
            <option [value]="grade.id">{{ grade.name }}</option>
          }
        </select>
      </label>
      <label>
        المجموعة
        <select
          [value]="query().groupId ?? ''"
          (change)="setFilter('groupId', $any($event.target).value)"
        >
          <option value="">الكل</option>
          @for (group of groups(); track group.id) {
            <option [value]="group.id">{{ group.name }}</option>
          }
        </select>
      </label>
      <label class="toggle">
        <input type="checkbox" [checked]="query().includeArchived" (change)="toggleArchived()" />
        عرض المؤرشفين
      </label>
    </div>

    @if (error(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }

    <table class="data">
      <thead>
        <tr>
          <th scope="col">الطالب</th>
          <th scope="col">الموبايل</th>
          <th scope="col">الصف</th>
          <th scope="col">ولي الأمر</th>
          <th scope="col">موبايل ولي الأمر</th>
          <th scope="col">المجموعات الحالية</th>
        </tr>
      </thead>
      <tbody>
        @for (student of page()?.items ?? []; track student.id) {
          <tr [class.archived]="!student.isActive">
            <td>
              <a [routerLink]="['/students', student.id]">{{ student.fullName }}</a>
              @if (!student.isActive) {
                <span class="badge">مؤرشف</span>
              }
            </td>
            <td dir="ltr">{{ student.phone }}</td>
            <td>{{ student.gradeName }}</td>
            <td>{{ student.guardianName }}</td>
            <td dir="ltr">{{ student.guardianPhone }}</td>
            <td>{{ student.activeGroups }}</td>
          </tr>
        } @empty {
          <tr>
            <td colspan="6">{{ page() === null ? 'جاري التحميل…' : 'لا يوجد طلاب.' }}</td>
          </tr>
        }
      </tbody>
    </table>

    @if (page(); as p) {
      <nav class="pager" aria-label="صفحات الطلاب">
        <button type="button" class="secondary" [disabled]="p.page <= 1" (click)="goTo(p.page - 1)">
          السابق
        </button>
        <span>صفحة {{ p.page }} من {{ pageCount() }} · {{ p.total }} طالب</span>
        <button
          type="button"
          class="secondary"
          [disabled]="p.page >= pageCount()"
          (click)="goTo(p.page + 1)"
        >
          التالي
        </button>
      </nav>
    }
  `,
})
export class StudentsPage implements OnInit {
  private readonly api = inject(StudentsApi);
  private readonly catalog = inject(CatalogApi);
  private readonly groupsApi = inject(GroupsApi);
  private readonly destroyRef = inject(DestroyRef);

  private readonly requests = new Subject<StudentQuery>();
  private readonly searches = new Subject<string>();

  protected readonly grades = signal<Grade[]>([]);
  protected readonly groups = signal<Group[]>([]);
  protected readonly searchText = signal('');
  protected readonly query = signal<StudentQuery>({ includeArchived: false, page: 1, pageSize });
  protected readonly page = signal<PagedResult<StudentListItem> | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly pageCount = computed(() => {
    const p = this.page();
    return p ? Math.max(1, Math.ceil(p.total / p.pageSize)) : 1;
  });

  ngOnInit(): void {
    // switchMap drops the answer of an older request when a newer one was sent.
    this.requests
      .pipe(
        switchMap((query) =>
          this.api.list(query).pipe(
            map((page): Loaded => ({ ok: true, page })),
            catchError((error: unknown) =>
              of<Loaded>({ ok: false, message: readApiFailure(error).general }),
            ),
          ),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((result) => {
        if (result.ok) {
          this.page.set(result.page);
          this.error.set(null);
        } else {
          this.error.set(result.message);
        }
      });

    this.searches
      .pipe(debounceTime(300), distinctUntilChanged(), takeUntilDestroyed(this.destroyRef))
      .subscribe((search) => this.update({ search, page: 1 }));

    this.catalog
      .grades()
      .subscribe({ next: (grades) => this.grades.set(grades), error: () => undefined });
    this.groupsApi
      .list()
      .subscribe({ next: (groups) => this.groups.set(groups), error: () => undefined });
    this.load();
  }

  protected onSearch(value: string): void {
    this.searchText.set(value);
    this.searches.next(value.trim());
  }

  setFilter(key: 'gradeId' | 'groupId', value: string): void {
    this.update({ [key]: value ? Number(value) : null, page: 1 });
  }

  toggleArchived(): void {
    this.update({ includeArchived: !this.query().includeArchived, page: 1 });
  }

  goTo(page: number): void {
    this.update({ page });
  }

  private update(change: Partial<StudentQuery>): void {
    this.query.update((q) => ({ ...q, ...change }));
    this.load();
  }

  private load(): void {
    this.requests.next(this.query());
  }
}
