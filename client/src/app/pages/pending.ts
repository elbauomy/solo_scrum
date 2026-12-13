import { Component, inject } from '@angular/core';
import { ActivatedRoute } from '@angular/router';
import { CardComponent, EmptyComponent, PageHeaderComponent } from '../shared/ui';

/** A page that is still being moved to the new version. */
@Component({
  selector: 'app-pending',
  standalone: true,
  imports: [PageHeaderComponent, CardComponent, EmptyComponent],
  template: `<app-page-header [title]="title" />
    <app-card><app-empty>This page is being moved to the new version.</app-empty></app-card>`,
})
export class PendingPage {
  readonly title = (inject(ActivatedRoute).snapshot.data['title'] as string) ?? 'Coming soon';
}
