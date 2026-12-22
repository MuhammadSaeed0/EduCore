import { DOCUMENT, NgTemplateOutlet } from '@angular/common';
import {
  Component,
  ElementRef,
  OnDestroy,
  OnInit,
  computed,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { RouterLink } from '@angular/router';
import { GroupsApi } from '../../core/api/groups.api';
import { DayOfWeek } from '../../core/api/models';
import { CentreService } from '../../core/centre.service';
import { Clock, weekdayOf } from '../../shared/clock';
import { readApiFailure } from '../../shared/errors';
import { dayNames, formatTime, weekOrder } from '../../shared/format';
import { ScrollRowDirective } from '../../shared/scroll-row';
import {
  Conflict,
  Slot,
  TimetableFilter,
  choices,
  findConflicts,
  matches,
  minutesOf,
  slotsOf,
  startHours,
} from './timetable';

const pageMarginMm = 8;
/** A4 landscape inside the margins, less a little for rounding. */
const printableMm = { width: 297 - 2 * pageMarginMm - 2, height: 210 - 2 * pageMarginMm - 4 };

/**
 * The week's sessions of every active group: day columns by hour on wide screens, one day at a
 * time on phones. A teacher booked twice at once is marked and listed at the top. Prints on one
 * landscape page under the centre's name and logo.
 */
@Component({
  selector: 'app-timetable-page',
  imports: [NgTemplateOutlet, RouterLink, ScrollRowDirective],
  template: `
    <div class="timetable-page">
      <div class="page-header no-print">
        <h1>الجدول الأسبوعي</h1>
        <div class="actions">
          <button type="button" (click)="print()" [disabled]="!visible().length">طباعة</button>
        </div>
      </div>

      <div class="toolbar no-print">
        <label>
          المدرس
          <select
            id="timetable-teacher"
            (change)="setFilter('teacherId', $any($event.target).value)"
          >
            <option value="" [selected]="filter().teacherId === null">الكل</option>
            @for (c of teachers(); track c.id) {
              <option [value]="c.id" [selected]="filter().teacherId === c.id">{{ c.name }}</option>
            }
          </select>
        </label>
        <label>
          الصف
          <select id="timetable-grade" (change)="setFilter('gradeId', $any($event.target).value)">
            <option value="" [selected]="filter().gradeId === null">الكل</option>
            @for (c of grades(); track c.id) {
              <option [value]="c.id" [selected]="filter().gradeId === c.id">{{ c.name }}</option>
            }
          </select>
        </label>
        <label>
          المادة
          <select
            id="timetable-subject"
            (change)="setFilter('subjectId', $any($event.target).value)"
          >
            <option value="" [selected]="filter().subjectId === null">الكل</option>
            @for (c of subjects(); track c.id) {
              <option [value]="c.id" [selected]="filter().subjectId === c.id">{{ c.name }}</option>
            }
          </select>
        </label>
      </div>

      @if (error(); as message) {
        <p class="status error" role="alert">{{ message }}</p>
      }

      @if (loaded()) {
        @if (shownConflicts().length) {
          <section
            class="status warning timetable-conflicts no-print"
            aria-labelledby="conflicts-title"
          >
            <h2 id="conflicts-title">مدرس في مكانين في نفس الوقت</h2>
            <ul>
              @for (c of shownConflicts(); track c.first.key + '|' + c.second.key) {
                <li [attr.data-teacher]="c.teacherId">{{ conflictText(c) }}</li>
              }
            </ul>
          </section>
        }

        @if (!visible().length) {
          <p class="card timetable-empty">
            {{
              slots().length
                ? 'لا توجد حصص تطابق الاختيار.'
                : 'لا توجد مواعيد للمجموعات بعد. أضف المواعيد من صفحة كل مجموعة.'
            }}
          </p>
        } @else {
          <!-- What is printed: the centre's name and logo over the week's grid. -->
          <div #sheet class="timetable-sheet">
            <header class="timetable-print-head">
              @if (centre.centre()?.branding?.logoUrl; as logo) {
                <img class="logo" [src]="logo" alt="" />
              }
              <div>
                <p class="centre-name">{{ centre.centre()?.name }}</p>
                <h2>الجدول الأسبوعي</h2>
                @if (filterText(); as text) {
                  <p class="filters">{{ text }}</p>
                }
              </div>
            </header>
            <div appScrollRow class="timetable-week scroll-row">
              <table class="timetable-grid" [style.min-width.rem]="5 + days().length * 6.5">
                <caption class="visually-hidden">
                  مواعيد المجموعات في الأسبوع حسب اليوم والساعة
                </caption>
                <thead>
                  <tr>
                    <th scope="col" class="hour-col">الساعة</th>
                    @for (d of days(); track d) {
                      <th scope="col" [class.today]="d === today">{{ dayNames[d] }}</th>
                    }
                  </tr>
                </thead>
                <tbody>
                  @for (h of hours(); track h) {
                    <tr [attr.data-hour]="h">
                      <th scope="row" class="hour">{{ hourText(h) }}</th>
                      @for (d of days(); track d) {
                        <td [attr.data-day]="d">
                          @for (s of cell(d, h); track s.key) {
                            <ng-container
                              [ngTemplateOutlet]="slotView"
                              [ngTemplateOutletContext]="{ $implicit: s }"
                            />
                          }
                        </td>
                      }
                    </tr>
                  }
                </tbody>
              </table>
            </div>
          </div>

          <div class="timetable-days no-print">
            <div
              appScrollRow
              class="tabs scroll-row"
              role="tablist"
              aria-label="أيام الأسبوع"
              (keydown)="moveFocus($event)"
            >
              @for (d of week; track d) {
                <button
                  type="button"
                  role="tab"
                  [id]="'day-tab-' + d"
                  [attr.aria-selected]="d === day()"
                  aria-controls="day-panel"
                  [tabIndex]="d === day() ? 0 : -1"
                  (click)="day.set(d)"
                >
                  {{ dayNames[d] }}
                  <span class="count">{{ onDay(d).length }}</span>
                </button>
              }
            </div>
            <div id="day-panel" role="tabpanel" [attr.aria-labelledby]="'day-tab-' + day()">
              <ul class="day-list">
                @for (s of onDay(day()); track s.key) {
                  <li>
                    <ng-container
                      [ngTemplateOutlet]="slotView"
                      [ngTemplateOutletContext]="{ $implicit: s }"
                    />
                  </li>
                } @empty {
                  <li class="day-empty">لا توجد حصص يوم {{ dayNames[day()] }}.</li>
                }
              </ul>
            </div>
          </div>
        }
      }
    </div>

    <ng-template #slotView let-s>
      <a
        class="slot"
        [class.conflict]="conflicted().has(s.key)"
        [attr.data-slot]="s.key"
        [routerLink]="['/groups', s.groupId]"
      >
        <span class="slot-time">{{ range(s) }}</span>
        <span class="slot-name">{{ s.groupName }}</span>
        <span class="slot-meta">{{ s.teacherName }} · {{ s.gradeName }}</span>
        @if (conflicted().has(s.key)) {
          <span class="pill warning slot-flag">تعارض</span>
        }
      </a>
    </ng-template>
  `,
})
export class TimetablePage implements OnInit, OnDestroy {
  protected readonly centre = inject(CentreService);
  private readonly api = inject(GroupsApi);
  private readonly doc = inject(DOCUMENT);
  private pageStyle: HTMLStyleElement | null = null;
  private readonly sheet = viewChild<ElementRef<HTMLElement>>('sheet');
  private readonly fit = () => this.fitToPage();
  private readonly unfit = () => this.clearFit();

  protected readonly dayNames = dayNames;
  protected readonly week = weekOrder;
  protected readonly today = weekdayOf(inject(Clock).today());

  protected readonly slots = signal<Slot[]>([]);
  protected readonly loaded = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly filter = signal<TimetableFilter>({
    teacherId: null,
    gradeId: null,
    subjectId: null,
  });
  /** The day shown on phones; today at first. */
  protected readonly day = signal<DayOfWeek>(this.today);

  protected readonly teachers = computed(() =>
    choices(
      this.slots(),
      (s) => s.teacherId,
      (s) => s.teacherName,
    ),
  );
  protected readonly grades = computed(() =>
    choices(
      this.slots(),
      (s) => s.gradeId,
      (s) => s.gradeName,
    ),
  );
  protected readonly subjects = computed(() =>
    choices(
      this.slots(),
      (s) => s.subjectId,
      (s) => s.subjectName,
    ),
  );

  protected readonly visible = computed(() => {
    const filter = this.filter();
    return this.slots().filter((s) => matches(s, filter));
  });
  /** Conflicts are found over the whole week, whatever is filtered out. */
  private readonly conflicts = computed(() => findConflicts(this.slots()));
  protected readonly conflicted = computed(
    () => new Set(this.conflicts().flatMap((c) => [c.first.key, c.second.key])),
  );
  /** The conflicts touching a session on show. */
  protected readonly shownConflicts = computed(() => {
    const filter = this.filter();
    return this.conflicts().filter((c) => matches(c.first, filter) || matches(c.second, filter));
  });
  /** Days with a session on show, Saturday first. */
  protected readonly days = computed(() => {
    const used = new Set(this.visible().map((s) => s.day));
    return weekOrder.filter((d) => used.has(d));
  });
  protected readonly hours = computed(() => startHours(this.visible()));
  protected readonly filterText = computed(() => {
    const f = this.filter();
    const name = (list: { id: number; name: string }[], id: number | null) =>
      list.find((c) => c.id === id)?.name;
    return [
      f.teacherId !== null ? `المدرس: ${name(this.teachers(), f.teacherId)}` : null,
      f.gradeId !== null ? `الصف: ${name(this.grades(), f.gradeId)}` : null,
      f.subjectId !== null ? `المادة: ${name(this.subjects(), f.subjectId)}` : null,
    ]
      .filter(Boolean)
      .join(' · ');
  });

  ngOnInit(): void {
    // Landscape whether printed with the button or the browser's own print command.
    this.pageStyle = this.doc.head.appendChild(this.doc.createElement('style'));
    this.pageStyle.textContent = `@page { size: A4 landscape; margin: ${pageMarginMm}mm; }`;
    // The browser's own print command fits the week to the page too.
    window.addEventListener('beforeprint', this.fit);
    window.addEventListener('afterprint', this.unfit);
    this.api.list().subscribe({
      next: (groups) => {
        this.slots.set(slotsOf(groups.filter((g) => g.isActive)));
        this.loaded.set(true);
      },
      error: (error: unknown) => this.error.set(readApiFailure(error).general),
    });
  }

  ngOnDestroy(): void {
    this.pageStyle?.remove();
    window.removeEventListener('beforeprint', this.fit);
    window.removeEventListener('afterprint', this.unfit);
  }

  protected setFilter(key: keyof TimetableFilter, value: string): void {
    this.filter.update((f) => ({ ...f, [key]: value ? Number(value) : null }));
  }

  protected cell(day: DayOfWeek, hour: number): Slot[] {
    return this.visible().filter(
      (s) => s.day === day && Math.floor(minutesOf(s.start) / 60) === hour,
    );
  }

  protected onDay(day: DayOfWeek): Slot[] {
    return this.visible().filter((s) => s.day === day);
  }

  protected range(slot: Slot): string {
    return `${formatTime(slot.start)} - ${formatTime(slot.end)}`;
  }

  protected hourText(hour: number): string {
    return formatTime(`${String(hour).padStart(2, '0')}:00:00`);
  }

  protected conflictText(c: Conflict): string {
    return (
      `${c.teacherName}، يوم ${dayNames[c.day]}: ${c.first.groupName} ${this.range(c.first)}` +
      ` و${c.second.groupName} ${this.range(c.second)}`
    );
  }

  /** Arrow keys move along the days (left is next in right-to-left text) and show that day. */
  protected moveFocus(event: KeyboardEvent): void {
    const index = weekOrder.indexOf(this.day());
    const last = weekOrder.length - 1;
    const next =
      event.key === 'ArrowLeft'
        ? Math.min(index + 1, last)
        : event.key === 'ArrowRight'
          ? Math.max(index - 1, 0)
          : event.key === 'Home'
            ? 0
            : event.key === 'End'
              ? last
              : null;
    if (next === null) {
      return;
    }
    event.preventDefault();
    const day = weekOrder[next];
    this.day.set(day);
    this.doc.getElementById(`day-tab-${day}`)?.focus();
  }

  protected print(): void {
    this.fitToPage();
    window.print();
  }

  /**
   * Lays the sheet out as printed, at the paper's width, and scales it down until it fits one
   * page: a busy week prints smaller rather than spilling onto a second page. The width grows as
   * the scale shrinks, so the scaled grid still spans the page.
   */
  private fitToPage(): void {
    const sheet = this.sheet()?.nativeElement;
    if (!sheet) {
      return;
    }
    this.clearFit();
    sheet.classList.add('print-fit');
    const px = 96 / 25.4;
    const width = printableMm.width * px;
    const height = printableMm.height * px;
    let zoom = 1;
    for (let i = 0; i < 4; i++) {
      sheet.style.width = `${width / zoom}px`;
      const next = Math.min(1, height / sheet.scrollHeight);
      if (Math.abs(next - zoom) < 0.005) {
        break;
      }
      zoom = next;
    }
    sheet.style.width = `${width / zoom}px`;
    // Narrowing back may have made it taller: never let it spill.
    zoom = Math.min(zoom, height / sheet.scrollHeight);
    sheet.style.zoom = String(zoom);
  }

  private clearFit(): void {
    const sheet = this.sheet()?.nativeElement;
    sheet?.classList.remove('print-fit');
    sheet?.style.removeProperty('width');
    sheet?.style.removeProperty('zoom');
  }
}
