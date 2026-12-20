import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { CardLabelsDirective } from './card-labels';

@Component({
  imports: [CardLabelsDirective],
  template: `
    <table appCardLabels class="data">
      <thead>
        <tr>
          <th scope="col">المدرس</th>
          <th scope="col">المطلوب</th>
          <th scope="col">المدفوع</th>
          <th scope="col"><span class="visually-hidden">إجراءات</span></th>
        </tr>
      </thead>
      <tbody>
        @for (r of rows(); track r) {
          <tr>
            <th scope="row">{{ r }}</th>
            <td>600</td>
            <td></td>
            <td><button type="button">صرف</button></td>
          </tr>
        } @empty {
          <tr>
            <td colspan="4">لا شيء</td>
          </tr>
        }
      </tbody>
      <tfoot>
        <tr>
          <th scope="row">الإجمالي</th>
          <td>600</td>
          <td>0</td>
          <td></td>
        </tr>
      </tfoot>
    </table>
  `,
})
class Host {
  readonly rows = signal(['محمد']);
}

describe('CardLabelsDirective', () => {
  async function render() {
    const fixture = TestBed.createComponent(Host);
    fixture.detectChanges();
    await fixture.whenStable();
    return fixture;
  }

  const labels = (row: Element) =>
    Array.from(row.querySelectorAll('th, td')).map((c) => c.getAttribute('data-label'));

  it('labels every value with its column header, from the table head', async () => {
    const fixture = await render();
    const table = (fixture.nativeElement as HTMLElement).querySelector('table')!;
    expect(table.classList).toContain('cards-on-phone');
    expect(labels(table.tBodies[0].rows[0])).toEqual(['المدرس', 'المطلوب', null, null]);
    // The footer's own header names its row; its figures are labelled.
    expect(labels(table.tFoot!.rows[0])).toEqual([null, 'المطلوب', 'المدفوع', null]);
  });

  it('labels rows added later and leaves full-width messages alone', async () => {
    const fixture = await render();
    const table = (fixture.nativeElement as HTMLElement).querySelector('table')!;
    fixture.componentInstance.rows.set(['محمد', 'أحمد']);
    fixture.detectChanges();
    await fixture.whenStable();
    await new Promise((resolve) => setTimeout(resolve));
    expect(labels(table.tBodies[0].rows[1])).toEqual(['المدرس', 'المطلوب', null, null]);

    fixture.componentInstance.rows.set([]);
    fixture.detectChanges();
    await fixture.whenStable();
    await new Promise((resolve) => setTimeout(resolve));
    const empty = table.tBodies[0].rows[0];
    expect(labels(empty)).toEqual([null]);
    expect(empty.classList).toContain('empty');
  });
});
