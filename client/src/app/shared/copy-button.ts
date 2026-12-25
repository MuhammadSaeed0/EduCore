import { Component, DestroyRef, inject, input, signal } from '@angular/core';

/** How long the button says the text was copied, in ms. */
const doneFor = 2500;

/** Copies a text, and says so on the button for a moment. */
@Component({
  selector: 'app-copy-button',
  template: `
    <button type="button" [class.secondary]="secondary()" (click)="copy()">
      <span aria-live="polite">{{
        state() === 'done' ? 'تم النسخ' : state() === 'failed' ? 'تعذر النسخ' : label()
      }}</span>
    </button>
  `,
})
export class CopyButton {
  readonly text = input.required<string>();
  readonly label = input.required<string>();
  readonly secondary = input(true);

  protected readonly state = signal<'idle' | 'done' | 'failed'>('idle');
  private timer: ReturnType<typeof setTimeout> | undefined;

  constructor() {
    inject(DestroyRef).onDestroy(() => clearTimeout(this.timer));
  }

  protected async copy(): Promise<void> {
    try {
      await navigator.clipboard.writeText(this.text());
      this.state.set('done');
    } catch {
      this.state.set('failed');
    }
    clearTimeout(this.timer);
    this.timer = setTimeout(() => this.state.set('idle'), doneFor);
  }
}
