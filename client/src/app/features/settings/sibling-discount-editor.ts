import {
  ChangeDetectionStrategy,
  Component,
  OnInit,
  computed,
  inject,
  signal,
} from '@angular/core';
import { BillingApi } from '../../core/api/billing.api';
import { SiblingDiscountRule } from '../../core/api/models';
import { FieldErrors, readApiFailure } from '../../shared/errors';
import { FieldErrorsComponent } from '../../shared/field-errors';
import { moneyInput, parseMoney } from '../../shared/format';

type Kind = SiblingDiscountRule['kind'];

const valueOf = (rule: SiblingDiscountRule): number | null =>
  rule.kind === 'Percentage' ? rule.percentBasisPoints : rule.amountPiasters;

/** The centre's siblings discount, given when a month's charges are made. */
@Component({
  selector: 'app-sibling-discount-editor',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FieldErrorsComponent],
  template: `
    <section class="card" aria-labelledby="sibling-title">
      <h2 id="sibling-title">خصم الإخوة</h2>
      <p class="muted">
        الإخوة هم الطلاب المسجلون على نفس موبايل ولي الأمر، وكل واحد منهم في مجموعة شغالة خلال
        الشهر. الأول هو الأقدم إضافة على النظام.
      </p>
      <p class="muted">
        الخصم ينزل وحده عند إنشاء اشتراكات الشهر. الاشتراكات الموجودة لا تتغير، ولا أي خصم مكتوب
        يدويًا.
      </p>

      @if (saved()) {
        <form (submit)="$event.preventDefault(); save()" novalidate>
          <fieldset class="stacked">
            <legend>نوع الخصم</legend>
            @for (option of kinds; track option.id) {
              <label class="toggle">
                <input
                  type="radio"
                  name="sibling-kind"
                  [value]="option.id"
                  [checked]="(kind() ?? 'none') === option.id"
                  (change)="setKind(option.kind)"
                />
                {{ option.label }}
              </label>
            }
          </fieldset>

          @if (kind()) {
            <div class="field narrow">
              <label for="sibling-value">{{
                kind() === 'Percentage' ? 'النسبة %' : 'المبلغ بالجنيه'
              }}</label>
              <input
                id="sibling-value"
                class="amount"
                inputmode="decimal"
                autocomplete="off"
                [value]="value()"
                (input)="value.set($any($event.target).value)"
              />
              <app-field-errors [errors]="errors()" field="percentBasisPoints" />
              <app-field-errors [errors]="errors()" field="amountPiasters" />
            </div>

            <fieldset class="stacked">
              <legend>الخصم لمين؟</legend>
              <label class="toggle">
                <input
                  type="radio"
                  name="sibling-who"
                  value="second"
                  [checked]="!all()"
                  (change)="all.set(false)"
                />
                من الأخ الثاني، والأول يدفع كامل
              </label>
              <label class="toggle">
                <input
                  type="radio"
                  name="sibling-who"
                  value="all"
                  [checked]="all()"
                  (change)="all.set(true)"
                />
                لكل الإخوة
              </label>
            </fieldset>
            <p class="muted">
              لو رقم ولي الأمر مشترك بين أسرتين، استثنِ الطالب من صفحته. المستثنى لا يأخذ الخصم ولا
              يُحسب أخًا لغيره.
            </p>
          }
          <app-field-errors [errors]="errors()" field="kind" />

          <div class="actions form-end">
            <button type="submit" [disabled]="busy() || !dirty()">حفظ خصم الإخوة</button>
          </div>
        </form>
      }

      @if (status(); as message) {
        <p class="status" role="status">{{ message }}</p>
      }
      @if (general(); as message) {
        <p class="status error" role="alert">{{ message }}</p>
      }
    </section>
  `,
})
export class SiblingDiscountEditorComponent implements OnInit {
  private readonly api = inject(BillingApi);

  protected readonly kinds: { id: string; kind: Kind; label: string }[] = [
    { id: 'none', kind: null, label: 'بدون خصم' },
    { id: 'Percentage', kind: 'Percentage', label: 'نسبة من الاشتراك' },
    { id: 'Fixed', kind: 'Fixed', label: 'مبلغ ثابت من الاشتراك' },
  ];
  protected readonly saved = signal<SiblingDiscountRule | null>(null);
  protected readonly kind = signal<Kind>(null);
  /** As typed: percentages are typed like amounts ("10", "12.5") and sent in hundredths. */
  protected readonly value = signal('');
  protected readonly all = signal(false);
  protected readonly busy = signal(false);
  protected readonly errors = signal<FieldErrors>({});
  protected readonly general = signal<string | null>(null);
  protected readonly status = signal<string | null>(null);

  protected readonly dirty = computed(() => {
    const saved = this.saved();
    if (!saved || (saved.kind === null && this.kind() === null)) {
      return false;
    }
    return (
      saved.kind !== this.kind() ||
      saved.allSiblings !== this.all() ||
      valueOf(saved) !== parseMoney(this.value())
    );
  });

  ngOnInit(): void {
    this.api.siblingDiscount().subscribe({
      next: (rule) => this.take(rule),
      error: (error: unknown) => this.general.set(readApiFailure(error).general),
    });
  }

  hasUnsavedChanges(): boolean {
    return this.dirty();
  }

  /** A percentage is not an amount, so changing the kind starts the value again. */
  protected setKind(kind: Kind): void {
    const saved = this.saved();
    this.kind.set(kind);
    this.value.set(kind && saved?.kind === kind ? moneyInput(valueOf(saved) ?? 0) : '');
    this.errors.set({});
    this.status.set(null);
  }

  protected save(): void {
    const kind = this.kind();
    const value = kind ? parseMoney(this.value()) : null;
    this.status.set(null);
    this.general.set(null);
    if (kind && value === null) {
      this.errors.set({
        [kind === 'Percentage' ? 'percentBasisPoints' : 'amountPiasters']: ['invalid_amount'],
      });
      return;
    }
    this.errors.set({});
    this.busy.set(true);
    this.api
      .setSiblingDiscount({
        kind,
        percentBasisPoints: kind === 'Percentage' ? value : null,
        amountPiasters: kind === 'Fixed' ? value : null,
        allSiblings: kind !== null && this.all(),
      })
      .subscribe({
        next: (rule) => {
          this.busy.set(false);
          this.take(rule);
          this.status.set('تم حفظ خصم الإخوة. يسري على الاشتراكات التي تُنشأ من الآن.');
        },
        error: (error: unknown) => {
          this.busy.set(false);
          const failure = readApiFailure(error);
          this.errors.set(failure.fields);
          this.general.set(failure.general);
        },
      });
  }

  private take(rule: SiblingDiscountRule): void {
    this.saved.set(rule);
    this.kind.set(rule.kind);
    this.value.set(rule.kind ? moneyInput(valueOf(rule) ?? 0) : '');
    this.all.set(rule.allSiblings);
  }
}
