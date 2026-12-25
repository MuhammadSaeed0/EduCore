import { Component, computed, input } from '@angular/core';
import { FieldErrors, errorMessage } from './errors';

/** Shows the server's messages for one field, linked to the input by id for screen readers. */
@Component({
  selector: 'app-field-errors',
  template: `
    @for (message of messages(); track message) {
      <p class="field-error" [id]="id()" role="alert">{{ message }}</p>
    }
  `,
})
export class FieldErrorsComponent {
  readonly errors = input.required<FieldErrors>();
  readonly field = input.required<string>();
  readonly id = input<string | null>(null);
  /** Words some codes for the page instead of the shared message (e.g. the platform's accounts). */
  readonly overrides = input<Readonly<Record<string, string>>>({});

  protected readonly messages = computed(() =>
    (this.errors()[this.field()] ?? []).map((code) => this.overrides()[code] ?? errorMessage(code)),
  );
}
