import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import qrcode from 'qrcode-generator';

/** Modules of empty space around the code, as the QR standard asks, so scanners find its edge. */
const quietZone = 4;

/**
 * The QR drawing of a text, as one SVG path (black squares on white). Error correction M keeps the
 * code readable on a creased or slightly dirty card.
 */
export function qrPath(text: string): { size: number; path: string } {
  const code = qrcode(0, 'M');
  // The densest mode that holds the text keeps the squares large and easy to read.
  const mode = /^\d+$/.test(text)
    ? 'Numeric'
    : /^[0-9A-Z $%*+\-./:]+$/.test(text)
      ? 'Alphanumeric'
      : 'Byte';
  code.addData(text, mode);
  code.make();
  const count = code.getModuleCount();
  const parts: string[] = [];
  for (let row = 0; row < count; row++) {
    for (let col = 0; col < count; col++) {
      if (code.isDark(row, col)) {
        parts.push(`M${col + quietZone} ${row + quietZone}h1v1h-1z`);
      }
    }
  }
  return { size: count + quietZone * 2, path: parts.join('') };
}

/** A QR code that scales to its box and prints sharply. */
@Component({
  selector: 'app-qr-code',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <svg
      [attr.viewBox]="'0 0 ' + drawing().size + ' ' + drawing().size"
      shape-rendering="crispEdges"
      role="img"
      [attr.aria-label]="label()"
    >
      <rect [attr.width]="drawing().size" [attr.height]="drawing().size" fill="#fff" />
      <path [attr.d]="drawing().path" fill="#000" />
    </svg>
  `,
  host: { class: 'qr-code' },
})
export class QrCodeComponent {
  readonly value = input.required<string>();
  readonly label = input('رمز QR');
  protected readonly drawing = computed(() => qrPath(this.value()));
}
