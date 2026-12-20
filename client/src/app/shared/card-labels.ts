import { AfterViewInit, Directive, ElementRef, OnDestroy, inject } from '@angular/core';

/**
 * On phones a `table.data` stacks each row into a card and hides its `<thead>`. This keeps every
 * value labelled: it copies each column's header text onto the cells of that column as
 * `data-label`, which `cards-on-phone` shows before the value (and screen readers read first).
 * The labels come from the `<thead>` itself, so a new column is labelled without more code.
 *
 * Not labelled: cells spanning several columns (messages, spacers), empty cells, headers that are
 * only visually hidden (actions), and a footer row's own header ("الإجمالي").
 */
@Directive({
  selector: 'table[appCardLabels]',
  host: { class: 'cards-on-phone' },
})
export class CardLabelsDirective implements AfterViewInit, OnDestroy {
  private readonly table: HTMLTableElement = inject(ElementRef<HTMLTableElement>).nativeElement;
  private observer: MutationObserver | null = null;

  ngAfterViewInit(): void {
    this.label();
    // Rows come and go with the data; label them as they appear.
    this.observer = new MutationObserver(() => this.label());
    this.observer.observe(this.table, { childList: true, subtree: true, characterData: true });
  }

  ngOnDestroy(): void {
    this.observer?.disconnect();
  }

  private label(): void {
    const headers = columnHeaders(this.table);
    for (const section of [...Array.from(this.table.tBodies), this.table.tFoot]) {
      if (!section) {
        continue;
      }
      for (const row of Array.from(section.rows)) {
        let column = 0;
        for (const cell of Array.from(row.cells)) {
          const span = cell.colSpan || 1;
          const footerHeader = section === this.table.tFoot && cell.tagName === 'TH';
          const text = span === 1 && !footerHeader && hasContent(cell) ? headers[column] : '';
          if (text) {
            if (cell.getAttribute('data-label') !== text) {
              cell.setAttribute('data-label', text);
            }
          } else if (cell.hasAttribute('data-label')) {
            cell.removeAttribute('data-label');
          }
          column += span;
        }
        row.classList.toggle('empty', row.cells.length === 1 && (row.cells[0].colSpan || 1) > 1);
      }
    }
  }
}

/** The visible text of each column's header, by column (colspans repeat their text). */
function columnHeaders(table: HTMLTableElement): string[] {
  const row = table.tHead?.rows[0];
  const headers: string[] = [];
  for (const cell of Array.from(row?.cells ?? [])) {
    const text = visibleText(cell);
    for (let i = 0; i < (cell.colSpan || 1); i++) {
      headers.push(text);
    }
  }
  return headers;
}

function visibleText(node: Node): string {
  if (node instanceof Element && node.classList.contains('visually-hidden')) {
    return '';
  }
  if (node.nodeType === Node.TEXT_NODE) {
    return node.textContent ?? '';
  }
  return Array.from(node.childNodes).map(visibleText).join('').replace(/\s+/g, ' ').trim();
}

function hasContent(cell: HTMLTableCellElement): boolean {
  return cell.children.length > 0 || (cell.textContent ?? '').trim() !== '';
}
