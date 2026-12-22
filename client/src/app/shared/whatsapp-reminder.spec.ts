import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { WhatsAppReminderComponent, reachableOnWhatsApp, whatsAppLink } from './whatsapp-reminder';

describe('WhatsApp reminders', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
    vi.restoreAllMocks();
  });

  it('knows which stored phones WhatsApp can reach', () => {
    expect(reachableOnWhatsApp('01012345678')).toBe(true);
    expect(reachableOnWhatsApp('01512345678')).toBe(true);
    expect(reachableOnWhatsApp('966501234567')).toBe(true);
    expect(reachableOnWhatsApp('0223456789')).toBe(false);
    expect(reachableOnWhatsApp('01312345678')).toBe(false);
    expect(reachableOnWhatsApp(null)).toBe(false);
    expect(reachableOnWhatsApp('')).toBe(false);
  });

  it('writes the message into the wa.me link', () => {
    expect(whatsAppLink('201012345678', 'أهلًا\nعليه 600 ج.م & شكرًا')).toBe(
      'https://wa.me/201012345678?text=' + encodeURIComponent('أهلًا\nعليه 600 ج.م & شكرًا'),
    );
  });

  async function render(): Promise<{ el: HTMLElement; detect: () => Promise<void> }> {
    const fixture = TestBed.createComponent(WhatsAppReminderComponent);
    fixture.componentRef.setInput('studentId', 5);
    fixture.componentRef.setInput('studentName', 'سارة');
    fixture.detectChanges();
    await fixture.whenStable();
    const el = fixture.nativeElement as HTMLElement;
    return {
      el,
      detect: async () => {
        fixture.detectChanges();
        await fixture.whenStable();
      },
    };
  }

  it('opens a tab at the click, then sends it to WhatsApp with the text from the server', async () => {
    const tab = { opener: {} as unknown, location: { href: '' }, close: vi.fn() };
    const open = vi.spyOn(window, 'open').mockReturnValue(tab as unknown as Window);
    const { el, detect } = await render();

    el.querySelector('button')!.click();
    expect(open).toHaveBeenCalledWith('', '_blank');
    const request = http.expectOne('/api/students/5/payment-reminder');
    expect(request.request.method).toBe('POST');
    await detect();
    expect(el.querySelector('button')!.disabled).toBe(true);

    request.flush({ phone: '201012345678', text: 'عليه 600 ج.م', remainingPiasters: 60000 });
    await detect();
    expect(tab.location.href).toBe(whatsAppLink('201012345678', 'عليه 600 ج.م'));
    expect(tab.opener).toBeNull();
    expect(el.querySelector('button')!.disabled).toBe(false);
    expect(el.querySelector('[role=alert]')).toBeNull();
  });

  it('closes the tab and says why when there is nothing to remind about', async () => {
    const tab = { opener: null, location: { href: '' }, close: vi.fn() };
    vi.spyOn(window, 'open').mockReturnValue(tab as unknown as Window);
    const { el, detect } = await render();

    el.querySelector('button')!.click();
    http
      .expectOne('/api/students/5/payment-reminder')
      .flush({ errors: { student: ['nothing_owed'] } }, { status: 409, statusText: 'Conflict' });
    await detect();
    expect(tab.close).toHaveBeenCalled();
    expect(tab.location.href).toBe('');
    expect(el.querySelector('[role=alert]')!.textContent).toContain(
      'لا يوجد على الطالب مبلغ مستحق',
    );
  });
});
