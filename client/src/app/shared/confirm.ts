import {
  Component,
  ElementRef,
  Injectable,
  effect,
  inject,
  signal,
  viewChild,
} from '@angular/core';

interface ConfirmRequest {
  message: string;
  confirmLabel: string;
  resolve: (confirmed: boolean) => void;
}

/** Asks the user to confirm an action, using the native <dialog> hosted by the shell. */
@Injectable({ providedIn: 'root' })
export class ConfirmService {
  readonly current = signal<ConfirmRequest | null>(null);

  ask(message: string, confirmLabel = 'تأكيد'): Promise<boolean> {
    this.current()?.resolve(false);
    return new Promise((resolve) => this.current.set({ message, confirmLabel, resolve }));
  }

  answer(confirmed: boolean): void {
    const request = this.current();
    this.current.set(null);
    request?.resolve(confirmed);
  }
}

@Component({
  selector: 'app-confirm-dialog',
  template: `
    <dialog
      #dialog
      class="confirm"
      (close)="confirm.answer(false)"
      aria-labelledby="confirm-message"
    >
      @if (confirm.current(); as request) {
        <p id="confirm-message">{{ request.message }}</p>
        <div class="actions">
          <button type="button" class="danger" (click)="confirm.answer(true)">
            {{ request.confirmLabel }}
          </button>
          <button type="button" class="secondary" (click)="confirm.answer(false)">إلغاء</button>
        </div>
      }
    </dialog>
  `,
})
export class ConfirmDialogComponent {
  protected readonly confirm = inject(ConfirmService);
  private readonly dialog = viewChild.required<ElementRef<HTMLDialogElement>>('dialog');

  constructor() {
    effect(() => {
      const element = this.dialog().nativeElement;
      const open = this.confirm.current() !== null;
      if (open && !element.open) {
        element.showModal?.();
      } else if (!open && element.open) {
        element.close();
      }
    });
  }
}
