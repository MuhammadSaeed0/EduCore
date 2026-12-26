import { TestBed } from '@angular/core/testing';
import { TemporaryPasswordComponent } from './temporary-password';

describe('TemporaryPasswordComponent', () => {
  async function render() {
    const fixture = TestBed.createComponent(TemporaryPasswordComponent);
    fixture.componentRef.setInput('name', 'منى السيد');
    fixture.componentRef.setInput('password', 'abcd-2345-efgh');
    document.body.appendChild(fixture.nativeElement);
    await fixture.whenStable();
    return { fixture, el: fixture.nativeElement as HTMLElement };
  }

  it('shows whose password it is, left to right, and moves the focus there', async () => {
    const { el } = await render();
    expect(el.querySelector('h3')!.textContent).toContain('منى السيد');
    const code = el.querySelector('code')!;
    expect(code.textContent!.trim()).toBe('abcd-2345-efgh');
    expect(code.dir).toBe('ltr');
    expect(el.textContent).toContain('لن تظهر مرة أخرى');
    expect(document.activeElement).toBe(el.querySelector('h3'));
  });

  it('copies the password alone', async () => {
    const { fixture, el } = await render();
    const writeText = vi.fn().mockResolvedValue(undefined);
    vi.stubGlobal('navigator', { ...navigator, clipboard: { writeText } });
    try {
      el.querySelector<HTMLButtonElement>('app-copy-button button')!.click();
      await fixture.whenStable();
      expect(writeText).toHaveBeenCalledWith('abcd-2345-efgh');
    } finally {
      vi.unstubAllGlobals();
    }
  });

  it('says when the person is done with it', async () => {
    const { fixture, el } = await render();
    const closed = vi.fn();
    fixture.componentInstance.closed.subscribe(closed);
    el.querySelector<HTMLButtonElement>('button.done')!.click();
    expect(closed).toHaveBeenCalledTimes(1);
  });
});
