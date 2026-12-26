import { Component, computed, input } from '@angular/core';
import { Group } from '../core/api/models';

export type GroupSeats = Pick<Group, 'activeStudents' | 'capacity'>;

/** Every seat is taken; a group without a limit is never full. */
export function isFull(group: GroupSeats): boolean {
  return group.capacity != null && group.activeStudents >= group.capacity;
}

/** The students of a group, "18 / 20" when it has a limit, with a mark when it is full. */
@Component({
  selector: 'app-seats',
  template: `
    @if (group().capacity; as capacity) {
      <bdi dir="ltr">{{ group().activeStudents }} / {{ capacity }}</bdi>
      @if (full()) {
        <span class="pill warning">مكتملة</span>
      }
    } @else {
      {{ group().activeStudents }}
    }
  `,
})
export class Seats {
  readonly group = input.required<GroupSeats>();
  protected readonly full = computed(() => isFull(this.group()));
}
