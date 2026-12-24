import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

/** A reminder built by the server: the WhatsApp number (international, digits) and the text. */
export interface PaymentReminder {
  phone: string;
  text: string;
  remainingPiasters: number;
}

/** An absence reminder: the month's unexcused absences in the groups the student is still in. */
export interface AbsenceReminder {
  phone: string;
  text: string;
  absent: number;
}

/** The centre's reminder wording (managers only). */
export interface ReminderTemplate {
  template: string;
  isDefault: boolean;
  defaultTemplate: string;
  placeholders: string[];
  /** A manager has saved the wording at least once, the default included (a setup step). */
  reviewed: boolean;
}

/** WhatsApp payment reminders to guardians. */
@Injectable({ providedIn: 'root' })
export class RemindersApi {
  private readonly http = inject(HttpClient);

  /**
   * Builds the reminder for what the student owes and records it. Refused with
   * `nothing_owed` or `no_mobile`.
   */
  prepare(studentId: number): Observable<PaymentReminder> {
    return this.http.post<PaymentReminder>(`/api/students/${studentId}/payment-reminder`, null);
  }

  /**
   * Builds the reminder about a month's ("yyyy-MM") unexcused absences and records it. Refused
   * with `no_absences` or `no_mobile`.
   */
  prepareAbsence(studentId: number, month: string): Observable<AbsenceReminder> {
    return this.http.post<AbsenceReminder>(`/api/students/${studentId}/absence-reminder`, null, {
      params: { month },
    });
  }

  template(): Observable<ReminderTemplate> {
    return this.http.get<ReminderTemplate>('/api/reminders/template');
  }

  /** Blank goes back to the default wording. */
  setTemplate(template: string): Observable<ReminderTemplate> {
    return this.http.put<ReminderTemplate>('/api/reminders/template', { template });
  }
}
