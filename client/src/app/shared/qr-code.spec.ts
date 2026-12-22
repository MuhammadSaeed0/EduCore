import { TestBed } from '@angular/core/testing';
import jsQR from 'jsqr';
import { QrCodeComponent, qrPath } from './qr-code';

/** Paints the drawn squares into pixels and reads them back the way the camera scanner does. */
function readBack(text: string): string | null {
  const { size, path } = qrPath(text);
  const scale = 4;
  const width = size * scale;
  const pixels = new Uint8ClampedArray(width * width * 4).fill(255);
  for (const [, x, y] of path.matchAll(/M(\d+) (\d+)/g)) {
    for (let dy = 0; dy < scale; dy++) {
      for (let dx = 0; dx < scale; dx++) {
        const i = ((Number(y) * scale + dy) * width + Number(x) * scale + dx) * 4;
        pixels[i] = pixels[i + 1] = pixels[i + 2] = 0;
      }
    }
  }
  return jsQR(pixels, width, width)?.data ?? null;
}

describe('QR codes', () => {
  it('draws a code that reads back as the same text', () => {
    expect(readBack('402718395561')).toBe('402718395561');
    expect(readBack('15-3')).toBe('15-3');
    expect(readBack('1234-987')).toBe('1234-987');
    expect(readBack('100000000000')).toBe('100000000000');
  });

  it('leaves four empty modules around the code for scanners', () => {
    const { size, path } = qrPath('402718395561');
    const xs = Array.from(path.matchAll(/M(\d+) (\d+)/g), (m) => Number(m[1]));
    expect(Math.min(...xs)).toBe(4);
    expect(Math.max(...xs)).toBe(size - 5);
  });

  it('renders as a labelled SVG', () => {
    const fixture = TestBed.createComponent(QrCodeComponent);
    fixture.componentRef.setInput('value', '402718395561');
    fixture.componentRef.setInput('label', 'كود حضور سارة');
    fixture.detectChanges();
    const svg = (fixture.nativeElement as HTMLElement).querySelector('svg')!;
    expect(svg.getAttribute('aria-label')).toBe('كود حضور سارة');
    expect(svg.getAttribute('viewBox')).toMatch(/^0 0 \d+ \d+$/);
    expect(svg.querySelector('path')!.getAttribute('d')).toContain('h1v1h-1z');
  });
});
