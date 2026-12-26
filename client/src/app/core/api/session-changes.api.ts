import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { AuthService } from '../auth.service';
import { SessionChange } from './models';

export interface MakeUpInput {
  date: string;
  /** "HH:mm:ss" */
  startTime: string;
  endTime: string;
  /** The cancelled date it stands in for, if any. */
  replacesDate: string | null;
  note: string | null;
  /** Save even though the teacher has another session then. */
  allowClash: boolean;
}

/** Another session of the same teacher at the asked time. */
export interface TeacherClash {
  groupId: number;
  groupName: string;
  startTime: string;
  endTime: string;
  makeUp: boolean;
}

/** The make-up saved, or nothing saved and the sessions it clashes with. */
export interface MakeUpResult {
  change: SessionChange | null;
  clashes: TeacherClash[];
}

/** The message for one family; `phone` is null when no number of theirs is on WhatsApp. */
export interface SessionChangeMessage {
  phone: string | null;
  guardianName: string | null;
  students: string[];
  text: string;
}

/** Cancelled and make-up sessions (dates are "yyyy-MM-dd"). */
@Injectable({ providedIn: 'root' })
export class SessionChangesApi {
  private readonly http = inject(HttpClient);
  /** A teacher reads their own groups' changes, through `/api/teacher`. */
  private readonly base = inject(AuthService).apiBase;

  list(from: string, to?: string, groupId?: number): Observable<SessionChange[]> {
    let params = new HttpParams().set('from', from);
    if (to) {
      params = params.set('to', to);
    }
    if (groupId !== undefined) {
      params = params.set('groupId', groupId);
    }
    return this.http.get<SessionChange[]>(`${this.base()}/session-changes`, { params });
  }

  cancel(groupId: number, date: string, reason: string): Observable<SessionChange> {
    return this.http.post<SessionChange>(`/api/groups/${groupId}/session-changes/cancel`, {
      date,
      reason,
    });
  }

  makeUp(groupId: number, input: MakeUpInput): Observable<MakeUpResult> {
    return this.http.post<MakeUpResult>(`/api/groups/${groupId}/session-changes/make-up`, input);
  }

  /** Takes a change back; answers it as it was. */
  undo(change: SessionChange): Observable<SessionChange> {
    return this.http.delete<SessionChange>(
      `/api/groups/${change.groupId}/session-changes/${change.id}`,
    );
  }

  messages(change: SessionChange): Observable<SessionChangeMessage[]> {
    return this.http.get<SessionChangeMessage[]>(
      `/api/groups/${change.groupId}/session-changes/${change.id}/messages`,
    );
  }
}
