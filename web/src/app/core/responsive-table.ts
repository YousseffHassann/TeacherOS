import { DestroyRef, Directive, ElementRef, NgZone, afterNextRender, inject } from '@angular/core';

/** Keep one interactive table, with translated column labels on its mobile cards. */
@Directive({
  selector: 'table[appResponsiveTable]',
  host: { class: 'responsive-table', role: 'table' },
})
export class ResponsiveTable {
  private readonly table = inject<ElementRef<HTMLTableElement>>(ElementRef).nativeElement;
  private readonly zone = inject(NgZone);
  private observer?: MutationObserver;

  constructor() {
    afterNextRender(() => this.zone.runOutsideAngular(() => {
      this.updateLabels();
      this.observer = new MutationObserver(() => this.updateLabels());
      this.observer.observe(this.table, { childList: true, subtree: true, characterData: true, attributes: true, attributeFilter: ['colspan'] });
    }));
    inject(DestroyRef).onDestroy(() => this.observer?.disconnect());
  }

  private updateLabels(): void {
    const headers = Array.from(this.table.tHead?.rows[0]?.cells ?? []);
    const labels = headers.flatMap(header => {
      header.scope ||= 'col';
      return Array(header.colSpan).fill(header.textContent?.trim() ?? '') as string[];
    });
    this.table.tHead?.setAttribute('role', 'rowgroup');
    for (const body of Array.from(this.table.tBodies)) {
      body.setAttribute('role', 'rowgroup');
      for (const row of Array.from(body.rows)) {
        row.setAttribute('role', 'row');
        let column = 0;
        let titleAssigned = false;
        for (const cell of Array.from(row.cells)) {
          cell.setAttribute('role', 'cell');
          const label = cell.colSpan === 1 ? labels[column] ?? '' : '';
          column += cell.colSpan;
          let caption = cell.querySelector<HTMLSpanElement>(':scope > .mobile-cell-label');
          if (label && !caption) {
            caption = document.createElement('span');
            caption.className = 'mobile-cell-label';
            caption.setAttribute('aria-hidden', 'true');
            cell.prepend(caption);
          }
          if (caption && caption.textContent !== label) caption.textContent = label;
          const thumbnail = cell.classList.contains('thumb-col');
          const selectionOnly = !!cell.querySelector('input[type="checkbox"], input[type="radio"]') &&
            !Array.from(cell.childNodes).some(node => node !== caption && node.textContent?.trim());
          cell.classList.toggle('table-card-title', !titleAssigned && !thumbnail && !selectionOnly && cell.colSpan === 1);
          if (!thumbnail && !selectionOnly) titleAssigned = true;
          cell.classList.toggle('table-card-wide', cell.colSpan > 1 || thumbnail || !!cell.querySelector('input, select, textarea, button') || (!label && !!cell.querySelector('a')));
        }
      }
    }
  }
}
