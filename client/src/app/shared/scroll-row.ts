import { AfterViewInit, Directive, ElementRef, OnDestroy, inject } from '@angular/core';

/**
 * A row of chips or tabs that scrolls sideways when it does not fit (the `scroll-row` styles
 * decide when). It marks the edges that hide more of them with `fade-left` / `fade-right`, so only
 * those fade, and keeps the chosen one (`aria-pressed` or `aria-selected` "true") in view, at the
 * start and whenever the choice changes. Physical sides, as the fade is drawn in physical directions; both RTL and LTR
 * scroll positions are read.
 */
@Directive({ selector: '[appScrollRow]' })
export class ScrollRowDirective implements AfterViewInit, OnDestroy {
  private readonly row: HTMLElement = inject(ElementRef<HTMLElement>).nativeElement;
  private mutations: MutationObserver | null = null;
  private resizes: ResizeObserver | null = null;
  private readonly onScroll = () => this.markEdges();

  ngAfterViewInit(): void {
    this.row.addEventListener('scroll', this.onScroll, { passive: true });
    // A different chip pressed or tab chosen (or some added): bring the chosen one into view.
    this.mutations = new MutationObserver(() => {
      this.showPressed();
      this.markEdges();
    });
    this.mutations.observe(this.row, {
      subtree: true,
      childList: true,
      attributes: true,
      attributeFilter: ['aria-pressed', 'aria-selected'],
    });
    if (typeof ResizeObserver !== 'undefined') {
      this.resizes = new ResizeObserver(() => this.markEdges());
      this.resizes.observe(this.row);
    }
    this.showPressed();
    this.markEdges();
  }

  ngOnDestroy(): void {
    this.row.removeEventListener('scroll', this.onScroll);
    this.mutations?.disconnect();
    this.resizes?.disconnect();
  }

  private showPressed(): void {
    const pressed = this.row.querySelector<HTMLElement>(
      '[aria-pressed="true"], [aria-selected="true"]',
    );
    if (!pressed || this.row.scrollWidth <= this.row.clientWidth) {
      return;
    }
    // Scroll the row only, never the page.
    const row = this.row.getBoundingClientRect();
    const chip = pressed.getBoundingClientRect();
    if (chip.left < row.left) {
      this.row.scrollBy({ left: chip.left - row.left - 16 });
    } else if (chip.right > row.right) {
      this.row.scrollBy({ left: chip.right - row.right + 16 });
    }
  }

  private markEdges(): void {
    const hidden = this.row.scrollWidth - this.row.clientWidth;
    const at = this.row.scrollLeft;
    const rtl = getComputedStyle(this.row).direction === 'rtl';
    // RTL rows start at 0 and scroll to negative values; LTR rows from 0 to positive ones.
    const left = hidden > 1 && (rtl ? hidden + at > 1 : at > 1);
    const right = hidden > 1 && (rtl ? at < -1 : hidden - at > 1);
    this.row.classList.toggle('fade-left', left);
    this.row.classList.toggle('fade-right', right);
  }
}
