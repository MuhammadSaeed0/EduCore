import { CardLabelsDirective } from '../../shared/card-labels';
import { DOCUMENT } from '@angular/common';
import { Component, OnDestroy, OnInit, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { BillingApi } from '../../core/api/billing.api';
import { FamilyStatement } from '../../core/api/models';
import { CentreService } from '../../core/centre.service';
import { amountInWords } from '../../shared/amount-words';
import { readApiFailure } from '../../shared/errors';
import { formatDate, formatMoney, formatMonth } from '../../shared/format';

/**
 * What a family owes up to this month, to print for the guardian: the student, then the
 * siblings sharing the guardian phone, each with their unpaid charges, oldest first.
 */
@Component({
  selector: 'app-family-statement-page',
  imports: [CardLabelsDirective, RouterLink],
  template: `
    @if (error(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }

    @if (statement(); as st) {
      <div class="page-header no-print">
        <p><a [routerLink]="['/students', id]">العودة إلى الطالب</a></p>
        <div class="actions">
          <button type="button" (click)="print()">طباعة</button>
        </div>
      </div>

      <article class="card receipt statement" aria-labelledby="statement-title">
        <header>
          @if (centre.centre()?.branding?.logoUrl; as logo) {
            <img class="logo" [src]="logo" alt="" />
          }
          <p class="centre-name">{{ centre.centre()?.name }}</p>
          @if (contact(); as line) {
            <p class="contact">{{ line }}</p>
          }
          <h1 id="statement-title">كشف حساب</h1>
        </header>

        <dl class="details">
          @if (st.guardianName) {
            <dt>ولي الأمر</dt>
            <dd>{{ st.guardianName }}</dd>
          }
          @if (st.guardianPhone) {
            <dt>رقم ولي الأمر</dt>
            <dd dir="ltr">{{ st.guardianPhone }}</dd>
          }
          <dt>التاريخ</dt>
          <dd dir="ltr">{{ date(st.date) }}</dd>
          <dt>المستحق حتى</dt>
          <dd>{{ month(st.month) }}</dd>
        </dl>

        @for (m of st.members; track m.studentId) {
          <section class="member" [attr.data-student]="m.studentId">
            <h2>
              {{ m.fullName }}
              @if (!m.isActive) {
                <span class="badge">مؤرشف</span>
              }
            </h2>
            @if (m.lines.length) {
              <table appCardLabels class="data">
                <thead>
                  <tr>
                    <th scope="col">الشهر</th>
                    <th scope="col">المجموعة</th>
                    <th scope="col">الاشتراك</th>
                    <th scope="col">المدفوع</th>
                    <th scope="col">الباقي</th>
                  </tr>
                </thead>
                <tbody>
                  @for (l of m.lines; track l.chargeId) {
                    <tr>
                      <td>{{ month(l.month) }}</td>
                      <td>{{ l.groupName }}</td>
                      <td>{{ money(l.netPiasters) }}</td>
                      <td>{{ money(l.paidPiasters) }}</td>
                      <td>{{ money(l.remainingPiasters) }}</td>
                    </tr>
                  }
                </tbody>
                <tfoot>
                  <tr>
                    <th scope="row" colspan="4">المستحق على {{ m.fullName }}</th>
                    <td>{{ money(m.duePiasters) }}</td>
                  </tr>
                </tfoot>
              </table>
            } @else {
              <p class="muted">لا يوجد مستحق.</p>
            }
          </section>
        }

        <p class="total">
          {{ st.members.length > 1 ? 'الإجمالي المستحق على الأسرة' : 'الإجمالي المستحق' }}:
          {{ money(st.duePiasters) }}
        </p>
        @if (centre.centre()?.currency === 'EGP' && st.duePiasters > 0) {
          <p class="in-words">{{ inWords(st.duePiasters) }}</p>
        }
        @if (st.moreSiblings) {
          <p class="muted more-siblings">
            يظهر أول {{ st.members.length - 1 }} من الإخوة فقط، والإجمالي لهم وحدهم.
          </p>
        }
        @if (centre.centre()?.branding?.receiptFooter; as footer) {
          <p class="footer">{{ footer }}</p>
        }
      </article>
    }
  `,
})
export class FamilyStatementPage implements OnInit, OnDestroy {
  protected readonly centre = inject(CentreService);
  private readonly api = inject(BillingApi);
  protected readonly id = Number(inject(ActivatedRoute).snapshot.paramMap.get('id'));

  protected readonly statement = signal<FamilyStatement | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly contact = computed(() => {
    const c = this.centre.centre();
    return [c?.address, c?.phone].filter(Boolean).join(' · ');
  });
  private readonly doc = inject(DOCUMENT);
  private pageStyle: HTMLStyleElement | null = null;

  ngOnInit(): void {
    this.api.familyStatement(this.id).subscribe({
      next: (statement) => this.statement.set(statement),
      error: (error: unknown) => this.error.set(readApiFailure(error).general),
    });
  }

  ngOnDestroy(): void {
    this.pageStyle?.remove();
  }

  protected print(): void {
    this.pageStyle ??= this.doc.head.appendChild(this.doc.createElement('style'));
    this.pageStyle.textContent = '@page { size: A4; margin: 12mm; }';
    window.print();
  }

  protected inWords(piasters: number): string {
    return amountInWords(piasters);
  }

  protected money(piasters: number): string {
    return formatMoney(piasters);
  }

  protected month(value: string): string {
    return formatMonth(value);
  }

  protected date(value: string): string {
    return formatDate(value);
  }
}
