import { Component, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ResponsiveTable } from './responsive-table';

@Component({
  imports: [ResponsiveTable],
  template: `<table appResponsiveTable class="table">
    <thead><tr>@if (selectable()) { <th>Select</th> }<th>{{ nameLabel() }}</th><th>{{ phoneLabel() }}</th><th></th></tr></thead>
    <tbody>
      @for (name of names(); track name) {
        <tr>@if (selectable()) { <td><input type="checkbox" aria-label="Select student" /></td> }<td>{{ name }}</td><td>01012345678</td><td><button (click)="edits.update(addOne)">Edit</button></td></tr>
      }
      @if (expanded()) { <tr><td colspan="3"><input aria-label="Feedback" /></td></tr> }
    </tbody>
  </table>`,
})
class TableHarness {
  readonly nameLabel = signal('Name');
  readonly phoneLabel = signal('Phone');
  readonly names = signal(['Nour']);
  readonly expanded = signal(false);
  readonly selectable = signal(false);
  readonly edits = signal(0);
  readonly addOne = (n: number) => n + 1;
}

describe('ResponsiveTable', () => {
  let fixture: ComponentFixture<TableHarness>;
  const settle = async () => {
    fixture.detectChanges();
    await fixture.whenStable();
    await new Promise((resolve) => setTimeout(resolve, 0));
  };

  beforeEach(async () => {
    fixture = TestBed.createComponent(TableHarness);
    await settle();
  });

  it('labels mobile cells from real column headings and retains table semantics', () => {
    const table = fixture.nativeElement.querySelector('table') as HTMLTableElement;
    expect(table.getAttribute('role')).toBe('table');
    expect(table.tHead?.rows[0].cells[0].scope).toBe('col');
    const label = table.tBodies[0].rows[0].cells[1].querySelector('.mobile-cell-label');
    expect(label?.textContent).toBe('Phone');
    expect(label?.getAttribute('aria-hidden')).toBe('true');
    expect(table.tBodies[0].rows[0].cells[0].classList.contains('table-card-title')).toBe(true);
  });

  it('updates labels after switching languages and after loading new rows', async () => {
    fixture.componentInstance.nameLabel.set('الاسم');
    fixture.componentInstance.phoneLabel.set('الهاتف');
    fixture.componentInstance.names.set(['Nour', 'Omar']);
    await settle();
    const rows = fixture.nativeElement.querySelectorAll('tbody tr') as NodeListOf<HTMLTableRowElement>;
    expect(rows.length).toBe(2);
    for (const row of rows) {
      expect(row.cells[0].querySelector('.mobile-cell-label')?.textContent).toBe('الاسم');
      expect(row.cells[1].querySelector('.mobile-cell-label')?.textContent).toBe('الهاتف');
    }
  });

  it('keeps a single working control and leaves expanded cells full width', async () => {
    fixture.nativeElement.querySelector('button').click();
    expect(fixture.componentInstance.edits()).toBe(1);
    expect(fixture.nativeElement.querySelectorAll('button').length).toBe(1);
    fixture.componentInstance.expanded.set(true);
    await settle();
    const cell = fixture.nativeElement.querySelector('td[colspan]') as HTMLTableCellElement;
    expect(cell.classList.contains('table-card-wide')).toBe(true);
    expect(cell.querySelector('.mobile-cell-label')).toBeNull();
    expect(cell.querySelector('input')).not.toBeNull();
  });

  it('uses the record name as the card title when a selection column comes first', async () => {
    fixture.componentInstance.selectable.set(true);
    await settle();
    const row = fixture.nativeElement.querySelector('tbody tr') as HTMLTableRowElement;
    expect(row.cells[0].classList.contains('table-card-title')).toBe(false);
    expect(row.cells[1].classList.contains('table-card-title')).toBe(true);
  });
});
