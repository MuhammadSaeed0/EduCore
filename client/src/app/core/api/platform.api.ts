import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import {
  BillingOverview,
  BillingSettings,
  BillingSettingsInput,
  CentreBilling,
  CentrePlatformPaymentInput,
  CentreReceipt,
  CentreStatus,
  NewPlatformCentre,
  NewPlatformManager,
  PlatformCentre,
  PlatformCentreInput,
  PlatformCentreSummary,
  PlatformManager,
  PlatformManagerInput,
  PlatformPlan,
  RenewalReminder,
  SubscriptionPeriodInput,
  TemporaryPassword,
} from './models';

/** Platform administration of centres (platform site only). */
@Injectable({ providedIn: 'root' })
export class PlatformApi {
  private readonly http = inject(HttpClient);
  private readonly base = '/api/platform';

  plans(): Observable<PlatformPlan[]> {
    return this.http.get<PlatformPlan[]>(`${this.base}/plans`);
  }

  centres(): Observable<PlatformCentreSummary[]> {
    return this.http.get<PlatformCentreSummary[]>(`${this.base}/centres`);
  }

  centre(id: number): Observable<PlatformCentre> {
    return this.http.get<PlatformCentre>(`${this.base}/centres/${id}`);
  }

  create(input: NewPlatformCentre): Observable<PlatformCentre> {
    return this.http.post<PlatformCentre>(`${this.base}/centres`, input);
  }

  update(id: number, input: PlatformCentreInput): Observable<PlatformCentre> {
    return this.http.put<PlatformCentre>(`${this.base}/centres/${id}`, input);
  }

  setStatus(id: number, status: CentreStatus): Observable<PlatformCentre> {
    return this.http.put<PlatformCentre>(`${this.base}/centres/${id}/status`, { status });
  }

  setPlan(id: number, planId: number): Observable<PlatformCentre> {
    return this.http.put<PlatformCentre>(`${this.base}/centres/${id}/plan`, { planId });
  }

  addDomain(id: number, hostName: string): Observable<PlatformCentre> {
    return this.http.post<PlatformCentre>(`${this.base}/centres/${id}/domains`, { hostName });
  }

  removeDomain(id: number, domainId: number): Observable<PlatformCentre> {
    return this.http.delete<PlatformCentre>(`${this.base}/centres/${id}/domains/${domainId}`);
  }

  setPrimaryDomain(id: number, domainId: number): Observable<PlatformCentre> {
    return this.http.put<PlatformCentre>(
      `${this.base}/centres/${id}/domains/${domainId}/primary`,
      null,
    );
  }

  addManager(id: number, input: NewPlatformManager): Observable<PlatformManager> {
    return this.http.post<PlatformManager>(`${this.base}/centres/${id}/managers`, input);
  }

  updateManager(
    id: number,
    managerId: number,
    input: PlatformManagerInput,
  ): Observable<PlatformCentre> {
    return this.http.put<PlatformCentre>(`${this.base}/centres/${id}/managers/${managerId}`, input);
  }

  setManagerActive(id: number, managerId: number, active: boolean): Observable<PlatformCentre> {
    return this.http.put<PlatformCentre>(
      `${this.base}/centres/${id}/managers/${managerId}/active`,
      { active },
    );
  }

  /** Makes a temporary password; the person chooses their own when they sign in with it. */
  resetManagerPassword(id: number, managerId: number): Observable<TemporaryPassword> {
    return this.http.post<TemporaryPassword>(
      `${this.base}/centres/${id}/managers/${managerId}/password`,
      null,
    );
  }

  deleteManager(id: number, managerId: number): Observable<PlatformCentre> {
    return this.http.delete<PlatformCentre>(`${this.base}/centres/${id}/managers/${managerId}`);
  }

  /** Hands the centre's ownership to this manager; the previous owner stays a master manager. */
  setManagerOwner(id: number, managerId: number): Observable<PlatformCentre> {
    return this.http.put<PlatformCentre>(
      `${this.base}/centres/${id}/managers/${managerId}/owner`,
      {},
    );
  }

  /** What the platform bills every centre, with this month's totals. */
  billing(): Observable<BillingOverview> {
    return this.http.get<BillingOverview>(`${this.base}/billing`);
  }

  centreBilling(id: number): Observable<CentreBilling> {
    return this.http.get<CentreBilling>(`${this.base}/centres/${id}/billing`);
  }

  addPeriod(id: number, input: SubscriptionPeriodInput): Observable<CentreBilling> {
    return this.http.post<CentreBilling>(`${this.base}/centres/${id}/billing/periods`, input);
  }

  updatePeriod(
    id: number,
    periodId: number,
    input: SubscriptionPeriodInput,
  ): Observable<CentreBilling> {
    return this.http.put<CentreBilling>(
      `${this.base}/centres/${id}/billing/periods/${periodId}`,
      input,
    );
  }

  removePeriod(id: number, periodId: number): Observable<CentreBilling> {
    return this.http.delete<CentreBilling>(
      `${this.base}/centres/${id}/billing/periods/${periodId}`,
    );
  }

  addCentrePayment(id: number, input: CentrePlatformPaymentInput): Observable<CentreBilling> {
    return this.http.post<CentreBilling>(`${this.base}/centres/${id}/billing/payments`, input);
  }

  removeCentrePayment(id: number, paymentId: number): Observable<CentreBilling> {
    return this.http.delete<CentreBilling>(
      `${this.base}/centres/${id}/billing/payments/${paymentId}`,
    );
  }

  centreReceipt(id: number, paymentId: number): Observable<CentreReceipt> {
    return this.http.get<CentreReceipt>(`${this.base}/centres/${id}/billing/payments/${paymentId}`);
  }

  /**
   * Prepares the renewal reminder for the centre's manager and records it. Refused (409) with
   * `no_subscription` or `no_manager_mobile`.
   */
  remindToRenew(id: number): Observable<RenewalReminder> {
    return this.http.post<RenewalReminder>(`${this.base}/centres/${id}/billing/reminder`, null);
  }

  /** Super admins only, like saving them. */
  billingSettings(): Observable<BillingSettings> {
    return this.http.get<BillingSettings>(`${this.base}/billing/settings`);
  }

  setBillingSettings(input: BillingSettingsInput): Observable<BillingSettings> {
    return this.http.put<BillingSettings>(`${this.base}/billing/settings`, input);
  }
}
