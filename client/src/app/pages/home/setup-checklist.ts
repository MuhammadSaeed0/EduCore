import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { SetupApi, SetupState, SetupStepKey } from '../../core/api/setup.api';
import { failureText } from '../../shared/errors';
import { IconComponent } from '../../shared/icon';

interface StepView {
  title: string;
  hint: string;
  link: string;
  query?: Record<string, string>;
}

/** What each step asks for and where it is done. */
const steps: Record<SetupStepKey, StepView> = {
  grades: {
    title: 'الصفوف الدراسية',
    hint: 'الصفوف اللي السنتر بيدرّس لها.',
    link: '/settings',
    query: { tab: 'catalog' },
  },
  subjects: {
    title: 'المواد',
    hint: 'المواد اللي بتتدرّس في السنتر.',
    link: '/settings',
    query: { tab: 'catalog' },
  },
  teacher: { title: 'مدرس واحد على الأقل', hint: 'من صفحة المدرسين.', link: '/teachers' },
  group: {
    title: 'مجموعة بمواعيدها',
    hint: 'المادة والصف والمدرس والاشتراك وأيام الحصص.',
    link: '/groups/new',
  },
  enrollment: {
    title: 'طالب مسجّل في مجموعة',
    hint: 'أضف الطالب، ثم سجّله في مجموعة من صفحته.',
    link: '/students/new',
  },
  branding: {
    title: 'شعار السنتر أو لونه',
    hint: 'يظهر في الصفحات والإيصالات.',
    link: '/settings',
    query: { tab: 'branding' },
  },
  reminder: {
    title: 'رسالة تذكير واتساب',
    hint: 'راجعها واحفظها، حتى لو مناسبة كما هي.',
    link: '/settings',
    query: { tab: 'reminders' },
  },
};

/**
 * The first-run checklist on the home page, for managers: what the centre still has to set up,
 * each step linking to where it is done. Shows while a step is missing, until a manager hides it
 * for the centre (allowed once the grades, subjects, a teacher and a scheduled group exist).
 */
@Component({
  selector: 'app-setup-checklist',
  imports: [RouterLink, IconComponent],
  template: `
    @if (visible(); as state) {
      <section class="card setup-checklist" aria-labelledby="setup-title">
        <div class="setup-head">
          <div>
            <h2 id="setup-title">ابدأ تجهيز السنتر</h2>
            <p class="muted">{{ doneCount() }} من {{ state.steps.length }} خطوات جاهزة.</p>
          </div>
          @if (state.canHide) {
            <button type="button" class="secondary" [disabled]="busy()" (click)="hide()">
              إخفاء
            </button>
          }
        </div>

        <ol class="setup-steps">
          @for (step of state.steps; track step.key) {
            <li [class.done]="step.done">
              <span class="setup-mark" aria-hidden="true">
                @if (step.done) {
                  <app-icon name="check" />
                } @else {
                  {{ $index + 1 }}
                }
              </span>
              <span class="setup-text">
                <a [routerLink]="view(step.key).link" [queryParams]="view(step.key).query">
                  {{ view(step.key).title }}
                </a>
                <span class="visually-hidden">{{ step.done ? '، تمت' : '، لم تتم' }}</span>
                <span class="muted">{{ view(step.key).hint }}</span>
              </span>
            </li>
          }
        </ol>

        @if (error(); as message) {
          <p class="status error" role="alert">{{ message }}</p>
        }
      </section>
    }
  `,
})
export class SetupChecklistComponent implements OnInit {
  private readonly api = inject(SetupApi);

  protected readonly state = signal<SetupState | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  /** Shown while a step is missing and no manager hid it. */
  protected readonly visible = computed(() => {
    const state = this.state();
    return state && !state.hidden && state.steps.some((s) => !s.done) ? state : null;
  });

  protected readonly doneCount = computed(
    () => this.state()?.steps.filter((s) => s.done).length ?? 0,
  );

  ngOnInit(): void {
    // Without the checklist the home page still works, so a failure just leaves it out.
    this.api.get().subscribe({ next: (state) => this.state.set(state), error: () => undefined });
  }

  protected view(key: SetupStepKey): StepView {
    return steps[key];
  }

  protected hide(): void {
    this.busy.set(true);
    this.error.set(null);
    this.api.hide().subscribe({
      next: (state) => {
        this.busy.set(false);
        this.state.set(state);
      },
      error: (error: unknown) => {
        this.busy.set(false);
        this.error.set(failureText(error));
      },
    });
  }
}
