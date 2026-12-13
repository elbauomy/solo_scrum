import { Component, inject } from '@angular/core';
import { Router } from '@angular/router';
import { Api } from '../core/api';
import { Session } from '../core/session';
import { CardComponent, FieldComponent, FormRunner, FormStatusComponent, PageHeaderComponent, PasswordInputComponent, buttonClass } from '../shared/ui';

@Component({
  selector: 'app-profile',
  standalone: true,
  imports: [PageHeaderComponent, CardComponent, FieldComponent, FormStatusComponent, PasswordInputComponent],
  template: `
    <app-page-header title="Your profile" description="Your account details and your password." />
    @if (me(); as m) {
      @if (m.user.mustChangePassword) {
        <p role="note" class="mb-5 rounded-xl border border-amber-200 bg-amber-50 px-4 py-2.5 text-sm text-amber-900">
          You signed in with a temporary password. Choose your own password to continue.
        </p>
      }
      <div class="grid gap-6 lg:grid-cols-2">
        <app-card title="Account">
          <dl class="grid grid-cols-[8rem_1fr] gap-y-2 text-sm">
            <dt class="text-slate-500">Name</dt><dd class="font-medium text-slate-900">{{ m.user.displayName }}</dd>
            <dt class="text-slate-500">User name</dt><dd class="font-mono text-xs leading-6">{{ m.user.username }}</dd>
            <dt class="text-slate-500">Email</dt><dd>@if (m.user.email) { {{ m.user.email }} } @else { <span class="text-slate-400">Not set</span> }</dd>
            <dt class="text-slate-500">Role</dt><dd>{{ m.user.roleName }}</dd>
          </dl>
          <p class="mt-4 text-xs text-slate-500">Only an administrator can change your name, email or role.</p>
        </app-card>
        <app-card [title]="m.user.hasPassword ? 'Change password' : 'Set a password'">
          <form #f class="space-y-3" (submit)="$event.preventDefault(); save(f)">
            @if (m.user.hasPassword) {
              <app-field [label]="m.user.mustChangePassword ? 'Temporary password' : 'Current password'">
                <app-password-input name="current" required autocomplete="current-password" />
              </app-field>
            }
            <app-field label="New password" [hint]="m.passwordRule">
              <app-password-input name="next" required autocomplete="new-password" />
            </app-field>
            <app-field label="New password again">
              <app-password-input name="confirm" required autocomplete="new-password" />
            </app-field>
            <button type="submit" [class]="btn" [disabled]="form.pending()">{{ form.pending() ? 'Saving…' : m.user.hasPassword ? 'Change password' : 'Set password' }}</button>
            <app-form-status [state]="form.state()" />
          </form>
        </app-card>
      </div>
    }
  `,
})
export class ProfilePage {
  private api = inject(Api);
  private session = inject(Session);
  private router = inject(Router);
  readonly me = this.session.me;
  readonly form = new FormRunner();
  readonly btn = buttonClass();

  async save(form: HTMLFormElement): Promise<void> {
    const f = new FormData(form);
    const [current, next, confirm] = ['current', 'next', 'confirm'].map((k) => String(f.get(k) ?? ''));
    const r = await this.form.run(() => this.api.post<{ message: string; redirect: string | null }>('profile/password', { current, next, confirm }));
    if (!r) return;
    form.querySelectorAll('input').forEach((i) => (i.value = ''));
    await this.session.load(true);
    if (r.redirect) await this.router.navigateByUrl(r.redirect);
  }
}
