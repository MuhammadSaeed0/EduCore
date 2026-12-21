import { Directive, ElementRef, Injector, afterNextRender, inject } from '@angular/core';

/**
 * Marks where a paged list starts. Its pager sits under a long list, so a page that turns calls
 * `show()` once the new page has arrived, and it is read from its first entry.
 */
@Directive({ selector: '[appListStart]', host: { class: 'list-start' } })
export class ListStart {
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);

  /** Scrolls to the start after the new entries are on screen. */
  show(): void {
    afterNextRender(() => this.host.nativeElement.scrollIntoView?.({ block: 'start' }), {
      injector: this.injector,
    });
  }
}
