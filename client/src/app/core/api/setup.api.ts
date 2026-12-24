import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

/** One step of the setup checklist, as the server names it. */
export type SetupStepKey =
  'grades' | 'subjects' | 'teacher' | 'group' | 'enrollment' | 'branding' | 'reminder';

export interface SetupStep {
  key: SetupStepKey;
  done: boolean;
}

/**
 * The centre's first-run checklist. `steps` holds only the steps that apply (a disabled feature's
 * step is left out); `canHide` once the grades, subjects, a teacher and a scheduled group exist.
 */
export interface SetupState {
  steps: SetupStep[];
  canHide: boolean;
  hidden: boolean;
}

/** For managers only: employees are refused. */
@Injectable({ providedIn: 'root' })
export class SetupApi {
  private readonly http = inject(HttpClient);

  get(): Observable<SetupState> {
    return this.http.get<SetupState>('/api/setup');
  }

  /** Hides the checklist for the whole centre, on the server. */
  hide(): Observable<SetupState> {
    return this.http.post<SetupState>('/api/setup/hide', {});
  }
}
