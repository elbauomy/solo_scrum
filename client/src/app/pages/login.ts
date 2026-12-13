import { Component, inject, signal } from '@angular/core';
import { ActivatedRoute, Router } from '@angular/router';
import { Api } from '../core/api';
import { Session } from '../core/session';
import { AutofocusDirective, FieldComponent, FieldDirective, FormRunner, FormStatusComponent, PasswordInputComponent, buttonClass } from '../shared/ui';

const SSO_MESSAGES: Record<string, string> = {
  'no-account': 'Your Microsoft account is not linked to a user here. Ask an administrator to add your work email to your user.',
  cancelled: 'Microsoft sign-in was cancelled.',
  expired: 'The Microsoft sign-in took too long or was opened in another browser. Please try again.',
  failed: 'Microsoft sign-in could not be completed. Please try again, or sign in with your password.',
  'no-email': 'Your Microsoft account did not share an email address, so it cannot be matched to a user.',
  off: 'Microsoft sign-in is not switched on.',
};

const POINTS = [
  ['Plan', 'Squads, lines of business and sprints in one place.'],
  ['Follow', "A timeline built automatically from everyone's availability."],
  ['Report', 'Burndown, velocity and health scores, ready to export.'],
];

@Component({
  selector: 'app-login',
  standalone: true,
  imports: [FieldComponent, FieldDirective, FormStatusComponent, PasswordInputComponent, AutofocusDirective],
  template: `
    <main class="grid min-h-screen lg:grid-cols-[1.15fr_1fr]">
      <section class="relative hidden overflow-hidden bg-neutral-950 text-white lg:flex lg:flex-col lg:justify-between lg:p-14">
        <div aria-hidden="true" class="absolute inset-0" style="background: radial-gradient(ellipse 70% 55% at 15% 0%, rgba(252,106,40,0.30), transparent 65%), radial-gradient(ellipse 60% 50% at 100% 100%, rgba(252,106,40,0.14), transparent 60%)"></div>
        <div aria-hidden="true" class="absolute -right-32 top-[58%] h-[3px] w-[150%] -rotate-[8deg] bg-gradient-to-r from-transparent via-orange-500 to-transparent opacity-70"></div>
        <div aria-hidden="true" class="absolute -right-32 top-[58%] mt-5 h-px w-[150%] -rotate-[8deg] bg-gradient-to-r from-transparent via-orange-500/50 to-transparent"></div>
        <img src="/brand/act-logo.png" alt="ACT" width="640" height="257" class="relative h-16 w-auto self-start" />
        <div class="relative max-w-xl">
          <h2 class="text-4xl font-semibold leading-tight tracking-tight">
            Every squad. Every sprint.
            <span class="block bg-gradient-to-r from-orange-400 to-orange-500 bg-clip-text text-transparent">One clear picture.</span>
          </h2>
          <ul class="mt-9 space-y-5">
            @for (p of points; track p[0]) {
              <li class="flex gap-4">
                <span aria-hidden="true" class="mt-1 h-2.5 w-2.5 shrink-0 rounded-full bg-orange-500 shadow-[0_0_12px_rgba(252,106,40,0.9)]"></span>
                <p class="text-[15px] text-neutral-300"><strong class="font-semibold text-white">{{ p[0] }}.</strong> {{ p[1] }}</p>
              </li>
            }
          </ul>
        </div>
        <p class="relative text-xs text-neutral-500">Advanced Computer Technology · Solo Scrum</p>
      </section>

      <section class="flex flex-col bg-slate-50">
        <div class="bg-neutral-950 px-6 py-5 lg:hidden">
          <img src="/brand/act-logo.png" alt="ACT" width="640" height="257" class="h-10 w-auto" />
        </div>
        <div class="flex flex-1 items-center justify-center px-5 py-10">
          <div class="w-full max-w-sm">
            <h1 class="text-2xl font-semibold tracking-tight text-slate-900">Welcome back</h1>
            <p class="mt-1 text-sm text-slate-500">Sign in to Solo Scrum to continue.</p>
            @if (endedMessage()) {
              <p role="status" class="mt-5 rounded-lg bg-amber-50 px-3 py-2 text-sm text-amber-900">{{ endedMessage() }}</p>
            }
            @if (ssoMessage()) {
              <p role="alert" class="mt-5 rounded-lg bg-red-50 px-3 py-2 text-sm text-red-700">{{ ssoMessage() }}</p>
            }
            <div class="mt-7 rounded-2xl border border-slate-200/80 bg-white p-6 shadow-[0_1px_2px_rgba(0,0,0,0.04),0_20px_40px_-20px_rgba(0,0,0,0.15)]">
              <form class="space-y-4" (submit)="$event.preventDefault(); submit(user.value, pw.value())">
                <app-field label="User name or email">
                  <input #user appField appAutofocus name="username" required autocomplete="username" autocapitalize="none" spellcheck="false" />
                </app-field>
                <app-field label="Password">
                  <app-password-input #pw name="password" required autocomplete="current-password" />
                </app-field>
                <button type="submit" [class]="btn" [disabled]="form.pending()">{{ form.pending() ? 'Saving…' : 'Sign in' }}</button>
                <app-form-status [state]="form.state()" />
              </form>
              @if (microsoft()) {
                <div class="my-5 flex items-center gap-3 text-xs text-slate-400" aria-hidden="true">
                  <span class="h-px flex-1 bg-slate-200"></span>or<span class="h-px flex-1 bg-slate-200"></span>
                </div>
                <a href="/api/auth/microsoft/start"
                  class="flex w-full items-center justify-center gap-2.5 rounded-lg border border-slate-300 bg-white px-3.5 py-2.5 text-sm font-medium text-slate-800 shadow-sm transition-colors hover:border-slate-400 hover:bg-slate-50">
                  <svg viewBox="0 0 21 21" aria-hidden="true" class="h-4 w-4"><rect x="1" y="1" width="9" height="9" fill="#f25022" /><rect x="11" y="1" width="9" height="9" fill="#7fba00" /><rect x="1" y="11" width="9" height="9" fill="#00a4ef" /><rect x="11" y="11" width="9" height="9" fill="#ffb900" /></svg>
                  Sign in with Microsoft
                </a>
              }
            </div>
          </div>
        </div>
      </section>
    </main>
  `,
})
export class LoginPage {
  private api = inject(Api);
  private session = inject(Session);
  private router = inject(Router);
  private route = inject(ActivatedRoute);
  readonly points = POINTS;
  readonly btn = buttonClass('primary', 'w-full py-2.5');
  readonly form = new FormRunner();
  readonly microsoft = signal(false);
  readonly endedMessage = signal<string | null>(null);
  readonly ssoMessage = signal<string | null>(null);

  async ngOnInit(): Promise<void> {
    document.title = 'Sign in · Solo Scrum';
    const q = this.route.snapshot.queryParamMap;
    if (q.get('sso')) this.ssoMessage.set(SSO_MESSAGES[q.get('sso')!] ?? SSO_MESSAGES['failed']);
    // Already signed in: go straight to the first page.
    const me = await this.session.load(true);
    if (me) {
      await this.router.navigateByUrl(me.firstPage);
      return;
    }
    const opts = await this.api.get<{ microsoft: boolean; idleMinutes: number }>('auth/options');
    this.microsoft.set(opts.microsoft);
    if (q.get('ended') === 'idle') this.endedMessage.set(`Your session ended after ${opts.idleMinutes} minutes without activity.`);
  }

  async submit(username: string, password: string): Promise<void> {
    const r = await this.form.run(() => this.api.post<{ redirect: string }>('auth/login', { username, password }), () => undefined);
    if (!r) return;
    const me = await this.session.load(true);
    await this.router.navigateByUrl(me?.user.mustChangePassword ? '/profile' : me?.firstPage ?? r.redirect);
  }
}
