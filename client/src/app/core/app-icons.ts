import { DOCUMENT, Injectable, inject } from '@angular/core';

/** The sizes phones ask for: iOS, Android's home screen, and Android's opening screen. */
export const appIconSizes = [180, 192, 512] as const;

export type AppIcons = Record<(typeof appIconSizes)[number], Blob>;

/**
 * Where a logo goes in a square icon. Phones cut icons into circles and other shapes, but never
 * inside the middle circle of 80%: the whole logo stays in it, in its own proportions.
 */
export function placeLogo(
  size: number,
  width: number,
  height: number,
): { x: number; y: number; width: number; height: number } {
  const scale = Math.min(
    (size * 0.72) / Math.max(width, height),
    (size * 0.8) / Math.hypot(width, height),
  );
  const [w, h] = [width * scale, height * scale];
  return { x: (size - w) / 2, y: (size - h) / 2, width: w, height: h };
}

/**
 * Draws the installed app's icons from a logo, here in the browser: the server has no picture
 * library, and only checks and stores the result.
 */
@Injectable({ providedIn: 'root' })
export class AppIconDrawer {
  private readonly doc = inject(DOCUMENT);

  async draw(logoUrl: string): Promise<AppIcons> {
    const logo = this.doc.createElement('img');
    logo.src = logoUrl;
    await logo.decode();
    const [i180, i192, i512] = await Promise.all(appIconSizes.map((size) => this.icon(logo, size)));
    return { 180: i180, 192: i192, 512: i512 };
  }

  private icon(logo: HTMLImageElement, size: number): Promise<Blob> {
    const canvas = this.doc.createElement('canvas');
    canvas.width = canvas.height = size;
    const pen = canvas.getContext('2d')!;
    // Logos are mostly drawn for light pages, and iOS turns see-through parts black.
    pen.fillStyle = '#ffffff';
    pen.fillRect(0, 0, size, size);
    pen.imageSmoothingQuality = 'high';
    const box = placeLogo(size, logo.naturalWidth, logo.naturalHeight);
    pen.drawImage(logo, box.x, box.y, box.width, box.height);
    return new Promise((resolve, reject) =>
      canvas.toBlob((blob) => (blob ? resolve(blob) : reject(new Error('no image'))), 'image/png'),
    );
  }
}
