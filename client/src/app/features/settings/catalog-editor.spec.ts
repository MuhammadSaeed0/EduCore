import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ConfirmService } from '../../shared/confirm';
import { type } from '../../testing/test-helpers';
import { CatalogEditorComponent, CatalogKind } from './catalog-editor';

describe('CatalogEditorComponent', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  async function render(
    kind: CatalogKind,
    items: unknown[],
  ): Promise<ComponentFixture<CatalogEditorComponent>> {
    const fixture = TestBed.createComponent(CatalogEditorComponent);
    fixture.componentRef.setInput('kind', kind);
    fixture.detectChanges();
    http.expectOne(`/api/${kind}`).flush(items);
    await fixture.whenStable();
    return fixture;
  }

  const el = (fixture: ComponentFixture<unknown>) => fixture.nativeElement as HTMLElement;

  it('lists the items', async () => {
    const fixture = await render('subjects', [
      { id: 1, name: 'رياضيات', isActive: true },
      { id: 2, name: 'فيزياء', isActive: true },
    ]);
    const rows = Array.from(el(fixture).querySelectorAll('tbody tr')).map(
      (r) => r.querySelector('td')!.textContent,
    );
    expect(rows).toEqual(['رياضيات', 'فيزياء']);
  });

  it('adds a subject and reloads the list', async () => {
    const fixture = await render('subjects', []);
    type(el(fixture).querySelector<HTMLInputElement>('#subjects-name')!, 'كيمياء');
    el(fixture).querySelector('form')!.dispatchEvent(new Event('submit'));

    const create = http.expectOne((r) => r.method === 'POST' && r.url === '/api/subjects');
    expect(create.request.body).toEqual({ name: 'كيمياء' });
    create.flush({ id: 3, name: 'كيمياء', isActive: true });
    http.expectOne('/api/subjects').flush([{ id: 3, name: 'كيمياء', isActive: true }]);
    await fixture.whenStable();

    expect(el(fixture).querySelector('tbody td')!.textContent).toBe('كيمياء');
    expect(el(fixture).querySelector<HTMLInputElement>('#subjects-name')!.value).toBe('');
  });

  it('shows a duplicate name next to the field', async () => {
    const fixture = await render('grades', [
      { id: 1, name: 'الصف الأول', sortOrder: 10, isActive: true },
    ]);
    type(el(fixture).querySelector<HTMLInputElement>('#grades-name')!, 'الصف الأول');
    el(fixture).querySelector('form')!.dispatchEvent(new Event('submit'));

    http
      .expectOne((r) => r.method === 'POST' && r.url === '/api/grades')
      .flush({ errors: { name: ['duplicate'] } }, { status: 409, statusText: 'Conflict' });
    await fixture.whenStable();

    expect(el(fixture).querySelector('.field-error')!.textContent).toContain(
      'هذه القيمة مستخدمة بالفعل',
    );
  });

  it('archives only after confirmation', async () => {
    const fixture = await render('subjects', [{ id: 4, name: 'أحياء', isActive: true }]);
    const ask = vi
      .spyOn(TestBed.inject(ConfirmService), 'ask')
      .mockResolvedValueOnce(false)
      .mockResolvedValueOnce(true);
    const archive = () =>
      Array.from(el(fixture).querySelectorAll<HTMLButtonElement>('.row-actions button')).find(
        (b) => b.textContent!.trim() === 'أرشفة',
      )!;

    archive().click();
    await fixture.whenStable();
    http.expectNone('/api/subjects/4/archive');

    archive().click();
    await fixture.whenStable();
    http.expectOne('/api/subjects/4/archive').flush({ id: 4, name: 'أحياء', isActive: false });
    http.expectOne('/api/subjects').flush([]);
    expect(ask).toHaveBeenCalledTimes(2);
  });
});
