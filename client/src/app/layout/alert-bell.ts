import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  OnInit,
  computed,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NavigationEnd, Params, Router, RouterLink } from '@angular/router';
import { filter } from 'rxjs';
import { AlertsApi, CentreAlert } from '../core/api/alerts.api';
import { readApiFailure } from '../shared/errors';
import { countOf, formatMoney, formatMonth } from '../shared/format';
import { IconComponent } from '../shared/icon';

interface AlertLine {
  alert: CentreAlert;
  title: string;
  /** Plain words about it. */
  text: string;
  /** "رياضيات أولى 20 / 20": a name and how much of it is used. */
  uses: { name: string; used: number; of: number }[];
  link: string[];
  params?: Params;
}

/** While pages change, the alerts are asked for again after this long. */
const refreshAfterMs = 60_000;

/**
 * The bell in the top bar: what needs attention in the centre now, each line linking to the page
 * that deals with it. The server decides who sees what; a line may be hidden until something new
 * is in it.
 */
@Component({
  selector: 'app-alert-bell',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [IconComponent, RouterLink],
  template: `
    <button
      #bell
      type="button"
      class="quiet bell"
      title="التنبيهات"
      [attr.aria-label]="lines().length ? 'التنبيهات: ' + lines().length : 'التنبيهات'"
      [attr.aria-expanded]="open()"
      aria-controls="alert-panel"
      (click)="toggle()"
    >
      <app-icon name="bell" />
      @if (lines().length) {
        <span class="bell-count" aria-hidden="true">{{ lines().length }}</span>
      }
    </button>

    @if (open()) {
      <section id="alert-panel" class="alert-panel" aria-label="التنبيهات">
        <h2>التنبيهات</h2>
        @if (error(); as message) {
          <p class="status error" role="alert">{{ message }}</p>
        }
        <ul>
          @for (line of lines(); track line.alert.kind) {
            <li>
              <a [routerLink]="line.link" [queryParams]="line.params" (click)="open.set(false)">
                <strong>{{ line.title }}</strong>
                @if (line.text) {
                  <span>{{ line.text }}</span>
                }
                @for (use of line.uses; track $index) {
                  <span
                    >{{ use.name }}: <bdi dir="ltr">{{ use.used }} / {{ use.of }}</bdi></span
                  >
                }
              </a>
              <button
                type="button"
                class="quiet"
                title="إخفاء لحد ما يحصل جديد"
                [attr.aria-label]="'إخفاء: ' + line.title"
                [disabled]="busy()"
                (click)="dismiss(line.alert)"
              >
                إخفاء
              </button>
            </li>
          } @empty {
            @if (!error()) {
              <li class="muted">مفيش حاجة محتاجة متابعة دلوقتي.</li>
            }
          }
        </ul>
      </section>
    }
  `,
  host: {
    '(document:click)': 'closeOutside($event)',
    '(document:keydown.escape)': 'closeByKey()',
  },
})
export class AlertBellComponent implements OnInit {
  private readonly api = inject(AlertsApi);
  private readonly router = inject(Router);
  private readonly destroyed = inject(DestroyRef);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly bell = viewChild.required<ElementRef<HTMLButtonElement>>('bell');
  private askedAt = 0;

  private readonly alerts = signal<CentreAlert[]>([]);
  protected readonly lines = computed(() => this.alerts().map(lineOf));
  protected readonly open = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  ngOnInit(): void {
    this.load();
    this.router.events
      .pipe(
        filter((event) => event instanceof NavigationEnd),
        takeUntilDestroyed(this.destroyed),
      )
      .subscribe(() => {
        this.open.set(false);
        if (Date.now() - this.askedAt >= refreshAfterMs) {
          this.load();
        }
      });
  }

  protected toggle(): void {
    this.open.update((open) => !open);
    if (this.open()) {
      this.load();
    }
  }

  protected dismiss(alert: CentreAlert): void {
    this.busy.set(true);
    this.error.set(null);
    this.api
      .dismiss(alert)
      .pipe(takeUntilDestroyed(this.destroyed))
      .subscribe({
        next: (left) => {
          this.busy.set(false);
          this.alerts.set(left);
          // The button that was pressed is gone with its line.
          this.bell().nativeElement.focus();
        },
        error: (error: unknown) => {
          this.busy.set(false);
          this.error.set(readApiFailure(error).general);
        },
      });
  }

  protected closeOutside(event: Event): void {
    // A dismissed line is out of the page by now, and pressing it was not outside.
    const target = event.target as Node;
    if (this.open() && target.isConnected && !this.host.nativeElement.contains(target)) {
      this.open.set(false);
    }
  }

  protected closeByKey(): void {
    if (this.open()) {
      this.open.set(false);
      this.bell().nativeElement.focus();
    }
  }

  private load(): void {
    this.askedAt = Date.now();
    this.error.set(null);
    this.api
      .list()
      .pipe(takeUntilDestroyed(this.destroyed))
      .subscribe({
        next: (alerts) => this.alerts.set(alerts),
        error: (error: unknown) => {
          // Behind a page nobody asked for the alerts: only the open panel says so.
          if (this.open()) {
            this.error.set(readApiFailure(error).general);
          }
        },
      });
  }
}

function lineOf(alert: CentreAlert): AlertLine {
  switch (alert.kind) {
    case 'absences': {
      const others = alert.count - alert.names.length;
      const names = alert.names.join('، ') + (others > 0 ? ` و${others} غيرهم` : '');
      return {
        alert,
        title: `غياب متتالي: ${countOf(alert.count, 'students')}`,
        text: `غابوا ${countOf(alert.inARow, 'ofSessions')} أو أكثر ورا بعض: ${names}.`,
        uses: [],
        link: ['/reports/absences'],
        params: { consecutive: alert.inARow },
      };
    }
    case 'money_due':
      return {
        alert,
        title: `لسه باقي من اشتراكات ${formatMonth(alert.month)}`,
        text: `${formatMoney(alert.totalPiasters)} على ${countOf(alert.count, 'ofStudents')}`,
        uses: [],
        link: ['/reports/overdue'],
      };
    case 'groups':
      return {
        alert,
        title: `مجموعات اكتملت أو قربت تكتمل: ${countOf(alert.count, 'groups')}`,
        text: '',
        uses: alert.groups.map((g) => ({ name: g.name, used: g.students, of: g.capacity })),
        link: alert.count === 1 ? ['/groups', String(alert.groups[0].id)] : ['/groups'],
      };
    case 'limits':
      return {
        alert,
        title: 'السنتر قرب من الحد المسموح',
        text: '',
        uses: alert.limits.map((l) => ({ name: l.name, used: l.usage, of: l.value })),
        link: ['/settings'],
        params: { tab: 'limits' },
      };
  }
}
