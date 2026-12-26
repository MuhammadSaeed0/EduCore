import { placeLogo } from './app-icons';

describe('placeLogo', () => {
  // A round mask may cut everything outside a circle of 80% of the icon.
  const insideCircle = (size: number, w: number, h: number) => {
    const box = placeLogo(size, w, h);
    return Math.hypot(box.width, box.height) <= size * 0.8 + 0.01;
  };

  it('keeps every logo inside the part no phone cuts, in its own proportions', () => {
    for (const [w, h] of [
      [300, 300],
      [1200, 200],
      [90, 400],
      [16, 16],
    ]) {
      expect(insideCircle(512, w, h)).toBe(true);
      const box = placeLogo(512, w, h);
      expect(box.width / box.height).toBeCloseTo(w / h, 5);
    }
  });

  it('centres it, and leaves a wide logo some air at the sides', () => {
    const box = placeLogo(200, 1000, 10);
    expect(box.width).toBeCloseTo(144, 5);
    expect(box.x).toBeCloseTo(28, 5);
    expect(box.y * 2 + box.height).toBeCloseTo(200, 5);
  });
});
