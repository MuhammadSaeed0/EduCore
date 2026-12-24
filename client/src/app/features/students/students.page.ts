import { Component, DestroyRef, OnInit, computed, inject, signal, viewChild } from '@angular/core';
import { ExportButtonComponent } from '../../shared/export-button';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { Subject, catchError, debounceTime, distinctUntilChanged, map, of, switchMap } from 'rxjs';
import { CatalogApi } from '../../core/api/catalog.api';
import { GroupsApi } from '../../core/api/groups.api';
import { Grade, Group, PagedResult, StudentListItem, StudentQuery } from '../../core/api/models';
import { StudentsApi } from '../../core/api/students.api';
import { readApiFailure } from '../../shared/errors';
import { AuthService } from '../../core/auth.service';
import { Permission } from '../../core/permissions';
import { CentreService } from '../../core/centre.service';
import { Clock } from '../../shared/clock';
import { ListStart } from '../../shared/list-start';
import { ScrollRowDirective } from '../../shared/scroll-row';
import { countOf, formatLongDate } from '../../shared/format';

const pageSize = 50;
/** More active groups than this and the chips keep to one scrolling row on wide screens too. */
const manyGroups = 12;

type Loaded =
  | { ok: true; page: PagedResult<StudentListItem>; turned: boolean }
  | { ok: false; message: string | null };

/** Students of the centre: search, filters and pages, all done by the server. */
@Component({
  selector: 'app-students-page',
  imports: [ExportButtonComponent, ListStart, RouterLink, ScrollRowDirective],
  template: `
    <div class="page-header">
      <div>
        <h1>الطلاب</h1>
        <p class="subtitle">{{ centreName() }} · {{ today }}</p>
      </div>
      <div class="actions">
        <app-export-button
          url="/api/students/export"
          fileName="students.csv"
          [params]="exportParams()"
        />
        @if (manager()) {
          <a class="button secondary" routerLink="/students/import">استيراد من ملف</a>
        }
        @if (auth.can(permission.students)) {
          <a class="button" routerLink="/students/new">طالب جديد</a>
        }
      </div>
    </div>

    <section class="card list-card" aria-labelledby="students-title">
      <div class="card-head">
        <h2 id="students-title">كل الطلاب</h2>
        <p class="muted">اضغط على أي طالب تشوف حسابه وحضوره</p>
      </div>

      <div class="toolbar">
        <label class="search">
          <span class="visually-hidden">بحث</span>
          <input
            type="search"
            placeholder="دوّر بالاسم أو موبايل الطالب أو ولي الأمر"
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
        <label class="toggle">
          <input type="checkbox" [checked]="query().includeArchived" (change)="toggleArchived()" />
          عرض المؤرشفين
        </label>
      </div>

      @if (activeGroups().length) {
        <!-- One scrolling row on phones, and on wide screens too once there are many groups. -->
        <div
          appScrollRow
          class="chips scroll-row"
          [class.one-row]="activeGroups().length > manyGroups"
          role="group"
          aria-label="المجموعة"
        >
          <button
            type="button"
            class="chip"
            [attr.aria-pressed]="!query().groupId"
            (click)="setFilter('groupId', '')"
          >
            كل المجموعات
          </button>
          @for (group of activeGroups(); track group.id) {
            <button
              type="button"
              class="chip"
              [attr.aria-pressed]="query().groupId === group.id"
              (click)="setFilter('groupId', '' + group.id)"
            >
              {{ group.name }}
            </button>
          }
        </div>
      }

      @if (error(); as message) {
        <p class="status error" role="alert">{{ message }}</p>
      }

      <table appListStart class="data cards-on-phone compact">
        <thead>
          <tr>
            <th scope="col">الطالب</th>
            <th scope="col">ولي الأمر</th>
            <th scope="col">موبايل الطالب</th>
            <th scope="col">المجموعات الحالية</th>
            <th scope="col">الحالة</th>
          </tr>
        </thead>
        <tbody>
          @for (student of page()?.items ?? []; track student.id) {
            <tr [class.archived]="!student.isActive">
              <td class="phone-head" data-label="الطالب">
                <a class="strong" [routerLink]="['/students', student.id]">{{
                  student.fullName
                }}</a>
                <small class="sub">{{ student.gradeName }}</small>
              </td>
              <td class="phone-meta" data-label="ولي الأمر">
                {{ student.guardianName || '—' }}
                @if (student.guardianPhone) {
                  <small class="sub" dir="ltr">{{ student.guardianPhone }}</small>
                }
              </td>
              <td
                class="phone-meta"
                [class.phone-hide]="!student.phone"
                data-label="موبايل الطالب"
                dir="ltr"
              >
                {{ student.phone || '—' }}
              </td>
              <td class="phone-meta" data-label="المجموعات الحالية">
                {{ groupCount(student.activeGroups) }}
              </td>
              <!-- On a phone only an archived student's card says so. -->
              <td class="phone-meta" [class.phone-hide]="student.isActive" data-label="الحالة">
                @if (student.isActive) {
                  <span class="pill positive">نشط</span>
                } @else {
                  <span class="pill">مؤرشف</span>
                }
              </td>
            </tr>
          } @empty {
            <tr class="empty">
              <td colspan="5">{{ page() === null ? 'جاري التحميل…' : 'لا يوجد طلاب.' }}</td>
            </tr>
          }
        </tbody>
      </table>

      @if (page(); as p) {
        <div class="list-footer">
          <span class="muted">{{ range() }}</span>
          <nav class="pager" aria-label="صفحات الطلاب">
            <button
              type="button"
              class="secondary"
              [disabled]="p.page <= 1"
              (click)="goTo(p.page - 1)"
            >
              السابق
            </button>
            <span>صفحة {{ p.page }} من {{ pageCount() }}</span>
            <button
              type="button"
              class="secondary"
              [disabled]="p.page >= pageCount()"
              (click)="goTo(p.page + 1)"
            >
              التالي
            </button>
          </nav>
        </div>
      }
    </section>
  `,
})
export class StudentsPage implements OnInit {
  private readonly api = inject(StudentsApi);
  private readonly catalog = inject(CatalogApi);
  private readonly groupsApi = inject(GroupsApi);
  private readonly destroyRef = inject(DestroyRef);
  private readonly centres = inject(CentreService);
  /** Only managers import students from a file. */
  protected readonly auth = inject(AuthService);
  protected readonly permission = Permission;
  protected readonly manager = this.auth.isManager;

  private readonly requests = new Subject<{ query: StudentQuery; turned: boolean }>();
  private readonly listStart = viewChild.required(ListStart);
  private readonly searches = new Subject<string>();

  protected readonly grades = signal<Grade[]>([]);
  protected readonly groups = signal<Group[]>([]);
  protected readonly searchText = signal('');
  protected readonly manyGroups = manyGroups;
  protected readonly query = signal<StudentQuery>({ includeArchived: false, page: 1, pageSize });
  protected readonly page = signal<PagedResult<StudentListItem> | null>(null);
  /** The filters the list shows now, for the export (every page, not this one). */
  protected readonly exportParams = computed(() => {
    const q = this.query();
    return {
      search: q.search?.trim() || null,
      gradeId: q.gradeId,
      groupId: q.groupId,
      includeArchived: q.includeArchived || null,
    };
  });
  protected readonly error = signal<string | null>(null);
  protected readonly activeGroups = computed(() => this.groups().filter((g) => g.isActive));
  protected readonly centreName = computed(() => this.centres.centre()?.name ?? '');
  protected readonly today = formatLongDate(inject(Clock).today());
  /** "يعرض 1–50 من 120". */
  protected readonly range = computed(() => {
    const p = this.page();
    if (!p || p.total === 0) {
      return 'لا يوجد طلاب';
    }
    const first = (p.page - 1) * p.pageSize + 1;
    const last = Math.min(p.total, p.page * p.pageSize);
    return `يعرض ${first}–${last} من ${countOf(p.total, 'ofStudents')}`;
  });
  protected readonly pageCount = computed(() => {
    const p = this.page();
    return p ? Math.max(1, Math.ceil(p.total / p.pageSize)) : 1;
  });

  ngOnInit(): void {
    // switchMap drops the answer of an older request when a newer one was sent.
    this.requests
      .pipe(
        switchMap(({ query, turned }) =>
          this.api.list(query).pipe(
            map((page): Loaded => ({ ok: true, page, turned })),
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
          if (result.turned) {
            this.listStart().show();
          }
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

  protected groupCount(count: number): string {
    return count === 0 ? '—' : countOf(count, 'groups');
  }

  goTo(page: number): void {
    this.update({ page }, true);
  }

  private update(change: Partial<StudentQuery>, turned = false): void {
    this.query.update((q) => ({ ...q, ...change }));
    this.load(turned);
  }

  private load(turned = false): void {
    this.requests.next({ query: this.query(), turned });
  }
}
