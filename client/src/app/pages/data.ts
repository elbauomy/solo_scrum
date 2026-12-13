import { Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Api } from '../core/api';
import { Session } from '../core/session';
import { CardComponent, FormRunner, FormStatusComponent, PageHeaderComponent, buttonClass, downloadClass } from '../shared/ui';

@Component({
  selector: 'app-data',
  standalone: true,
  imports: [RouterLink, PageHeaderComponent, CardComponent, FormStatusComponent],
  template: `
    <app-page-header title="Import & Backup" description="Keep a copy of your data in Excel, and bring work items in from a spreadsheet." />
    <div class="grid gap-6 lg:grid-cols-2">
      @if (session.can('data.backup')) {
        <app-card title="Full backup">
          <p class="mb-3 text-sm text-slate-600">
            Downloads one Excel file with every table: squads, lines of business, members, work items and their history, sprints, releases, standups and settings.
            Currently {{ counts().items }} work item(s), {{ counts().sprints }} sprint(s) and {{ counts().standups }} standup note(s).
          </p>
          <a href="/api/export/backup" download [class]="download">Download full backup (Excel)</a>
          <p class="mt-3 text-xs text-slate-500">Download a backup now and then, for example at the end of each sprint.</p>
        </app-card>
      }

      @if (session.can('sprints.import')) {
        <app-card title="Import a sprint planning sheet" sectionClass="lg:col-span-2">
          <p class="mb-3 text-sm text-slate-600">
            Upload the sheet you use in sprint planning (the Sonata layout, as Excel or CSV). It creates or updates the sprint, each member's capacity, the user stories and their tasks.
          </p>
          <a routerLink="/sprints/import" [class]="primaryBtn">Open sprint planning import</a>
        </app-card>
      }

      @if (session.can('data.import')) {
        <app-card title="Import work items from Excel">
          <ol class="mb-3 list-decimal space-y-1 pl-5 text-sm text-slate-600">
            <li>Download the template and fill one row per item (epics, features, stories, bugs, tasks).</li>
            <li>Upload it and click <strong>Check file</strong>. Every problem is listed with its row number.</li>
            <li>When the file is valid, click <strong>Import</strong>. Nothing is imported if any row has a problem.</li>
          </ol>
          <a href="/api/export/template" download [class]="download + ' mb-4'">Download the template</a>
          <div class="space-y-3">
            <input type="file" name="file" accept=".xlsx" aria-label="Excel file" (change)="pick($any($event.target).files)"
              class="block w-full text-sm text-slate-700 file:mr-3 file:rounded-md file:border file:border-slate-300 file:bg-white file:px-3 file:py-2 file:text-sm file:font-medium hover:file:bg-slate-50" />
            <div class="flex gap-2">
              <button type="button" [class]="secondaryBtn" [disabled]="form.pending()" (click)="run('check')">{{ form.pending() ? 'Working…' : 'Check file' }}</button>
              <button type="button" [class]="primaryBtn" [disabled]="form.pending()" (click)="run('import')">Import</button>
            </div>
            <app-form-status [state]="form.state()" />
          </div>
          <p class="mt-3 text-xs text-slate-500">Lines of business, squads and members must already exist. Imported items are added to the backlog; existing items are never changed.</p>
        </app-card>
      }
    </div>
  `,
})
export class DataPage {
  private api = inject(Api);
  readonly session = inject(Session);
  readonly counts = signal({ items: 0, sprints: 0, standups: 0 });
  readonly file = signal<File | null>(null);
  readonly form = new FormRunner();
  readonly primaryBtn = buttonClass();
  readonly secondaryBtn = buttonClass('secondary');
  readonly download = downloadClass;

  async ngOnInit(): Promise<void> {
    this.counts.set(await this.api.get('data/summary'));
  }

  pick(files: FileList | null): void {
    this.file.set(files?.[0] ?? null);
    this.form.clear();
  }

  // The chosen file stays on the page, so "Check file" and then "Import" use the same file.
  async run(mode: 'check' | 'import'): Promise<void> {
    const file = this.file();
    if (!file) {
      this.form.state.set({ error: 'Please choose an Excel (.xlsx) file.' });
      return;
    }
    const fd = new FormData();
    fd.set('file', file);
    fd.set('mode', mode);
    const r = await this.form.run(() => this.api.upload('import/items', fd));
    if (r && mode === 'import') this.counts.set(await this.api.get('data/summary'));
  }
}
