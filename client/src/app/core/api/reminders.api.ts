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

export interface ReminderStudent {
  id: number;
  fullName: string;
  isActive: boolean;
  /** What the student owes up to the month. */
  remainingPiasters: number;
  /** A reminder opened in the month named the student; a sibling's own reminder does not. */
  reminded: boolean;
}

/** The latest reminder opened in WhatsApp for a family in the month. */
export interface LastReminder {
  id: number;
  createdAtUtc: string;
  byName: string;
  /** What the message asked for, which may differ from what is owed now. */
  amountPiasters: number;
  /** How long the signed-in person can still undo it; 0 when they cannot. */
  undoSeconds: number;
}

/** A guardian who owes money, siblings together. */
export interface ReminderRow {
  /** Where the message goes, or null when no number on file is a mobile. */
  whatsAppNumber: string | null;
  /** The number as it is on file, to call. */
  phone: string | null;
  guardianName: string | null;
  students: ReminderStudent[];
  remainingPiasters: number;
  last: LastReminder | null;
}

/** Everyone who owes money up to the month, largest amount first. */
export interface ReminderList {
  month: string;
  rows: ReminderRow[];
}

/** The message to open in WhatsApp, and the family's row as it is now. */
export interface OpenedReminder {
  phone: string;
  text: string;
  row: ReminderRow;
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

  /** The guardians who owe money up to the month ("yyyy-MM"), with who was already reminded. */
  list(month: string): Observable<ReminderList> {
    return this.http.get<ReminderList>('/api/reminders', { params: { month } });
  }

  /**
   * Builds one message for the student's family and records it as opened. `seenReminderId` is the
   * latest reminder the page shows for them. Refused with `already_reminded` when there is a newer
   * one, `nothing_owed` or `no_mobile`.
   */
  open(
    month: string,
    studentId: number,
    seenReminderId: number | null,
  ): Observable<OpenedReminder> {
    return this.http.post<OpenedReminder>(
      '/api/reminders',
      { studentId, seenReminderId },
      { params: { month } },
    );
  }

  /** Within a minute, by the person who opened it; refused with `undo_closed` otherwise. */
  undo(reminderId: number): Observable<void> {
    return this.http.delete<void>(`/api/reminders/${reminderId}`);
  }

  template(): Observable<ReminderTemplate> {
    return this.http.get<ReminderTemplate>('/api/reminders/template');
  }

  /** Blank goes back to the default wording. */
  setTemplate(template: string): Observable<ReminderTemplate> {
    return this.http.put<ReminderTemplate>('/api/reminders/template', { template });
  }
}
