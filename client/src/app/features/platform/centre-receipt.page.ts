import { DOCUMENT } from '@angular/common';
import { Component, OnDestroy, OnInit, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { CentreReceipt } from '../../core/api/models';
import { PlatformApi } from '../../core/api/platform.api';
import { AuthService } from '../../core/auth.service';
import { PlatformBrandingService } from '../../core/platform-branding.service';
import { platformTitle } from '../../core/site';
import { amountInWords } from '../../shared/amount-words';
import { CardLabelsDirective } from '../../shared/card-labels';
import { readApiFailure } from '../../shared/errors';
import { formatDate, formatMoney, paymentMethodNames, planName } from '../../shared/format';

/**
 * The receipt a centre gets for what it paid the platform, on one A4 page: the platform's look, the
 * centre, the periods the money went to and the amount in words. The platform's own notes on the
 * payment are not on it.
 */
@Component({
  selector: 'app-centre-receipt-page',
  imports: [CardLabelsDirective, RouterLink],
  template: `
    <p class="no-print">
      <a [routerLink]="['/centres', centreId]" [queryParams]="{ tab: 'billing' }"
        >العودة إلى اشتراك السنتر</a
      >
    </p>

    @if (error(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }

    @if (receipt(); as r) {
      <div class="receipt-toolbar no-print">
        <button type="button" (click)="print()">طباعة</button>
      </div>
      @if (r.issuerName === null && auth.isPlatformSuperAdmin()) {
        <p class="status issuer-hint no-print" role="note">
          الإيصال يظهر باسم "{{ fallbackIssuer }}".
          <a routerLink="/platform-settings">اكتب اسم الجهة التي تصدر الإيصالات</a>
        </p>
      }

      <article class="card receipt centre-receipt" aria-labelledby="receipt-title">
        <header>
          @if (look()?.logoUrl; as logo) {
            <img class="logo" [src]="logo" alt="" />
          }
          <p class="centre-name issuer">{{ r.issuerName ?? fallbackIssuer }}</p>
          <h1 id="receipt-title">
            إيصال رقم <span dir="ltr">{{ r.number }}</span>
          </h1>
        </header>

        <dl class="details">
          <dt>السنتر</dt>
          <dd>{{ r.centreName }}</dd>
          @if (r.centreAddress) {
            <dt>العنوان</dt>
            <dd>{{ r.centreAddress }}</dd>
          }
          @if (r.centrePhone) {
            <dt>التليفون</dt>
            <dd dir="ltr">{{ r.centrePhone }}</dd>
          }
          <dt>تاريخ الدفع</dt>
          <dd dir="ltr">{{ date(r.paidOn) }}</dd>
          <dt>طريقة الدفع</dt>
          <dd>{{ methodNames[r.method] }}</dd>
          @if (r.reference) {
            <dt>رقم العملية</dt>
            <dd>
              <bdi>{{ r.reference }}</bdi>
            </dd>
          }
          <dt>استلم المبلغ</dt>
          <dd>{{ r.recordedByName }}</dd>
        </dl>

        <table appCardLabels class="data">
          <thead>
            <tr>
              <th scope="col">الفترة</th>
              <th scope="col">الخطة</th>
              <th scope="col">سعر الفترة</th>
              <th scope="col">المدفوع لها</th>
            </tr>
          </thead>
          <tbody>
            @for (p of r.periods; track p.startsOn) {
              <tr>
                <td>
                  <span
                    >من <bdi>{{ date(p.startsOn) }}</bdi> إلى <bdi>{{ date(p.endsOn) }}</bdi></span
                  >
                </td>
                <td>{{ plan(p.planCode) }}</td>
                <td>{{ money(p.pricePiasters) }}</td>
                <td>{{ money(p.amountPiasters) }}</td>
              </tr>
            }
            @if (r.aheadPiasters > 0) {
              <tr class="ahead">
                <td>مدفوع مقدمًا لفترة قادمة</td>
                <td>—</td>
                <td>—</td>
                <td>{{ money(r.aheadPiasters) }}</td>
              </tr>
            }
          </tbody>
        </table>
        <p class="total">الإجمالي: {{ money(r.amountPiasters) }}</p>
        <p class="in-words">{{ inWords(r.amountPiasters) }}</p>

        @if (look()?.receiptFooter; as footer) {
          <p class="footer">{{ footer }}</p>
        }
      </article>
    }
  `,
})
export class CentreReceiptPage implements OnInit, OnDestroy {
  protected readonly auth = inject(AuthService);
  private readonly api = inject(PlatformApi);
  private readonly doc = inject(DOCUMENT);
  private readonly branding = inject(PlatformBrandingService);
  private readonly params = inject(ActivatedRoute).snapshot.paramMap;

  protected readonly centreId = Number(this.params.get('id'));
  protected readonly look = computed(() => this.branding.look());
  protected readonly receipt = signal<CentreReceipt | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly fallbackIssuer = platformTitle;
  protected readonly methodNames = paymentMethodNames;

  /** There from the start, so the browser's own print command gets the size too. */
  private pageStyle: HTMLStyleElement | null = null;

  ngOnInit(): void {
    this.pageStyle = this.doc.head.appendChild(this.doc.createElement('style'));
    this.pageStyle.textContent = '@page { size: A4; margin: 12mm; }';
    this.api.centreReceipt(this.centreId, Number(this.params.get('paymentId'))).subscribe({
      next: (receipt) => this.receipt.set(receipt),
      error: (error: unknown) => this.error.set(readApiFailure(error).general),
    });
  }

  ngOnDestroy(): void {
    this.pageStyle?.remove();
  }

  protected print(): void {
    window.print();
  }

  protected inWords(piasters: number): string {
    return amountInWords(piasters);
  }

  protected plan(code: string): string {
    return planName(code);
  }

  protected date(value: string): string {
    return formatDate(value);
  }

  protected money(piasters: number): string {
    return formatMoney(piasters);
  }
}
