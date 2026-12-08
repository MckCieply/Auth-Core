import { inject } from '@angular/core';
import { Params, Router, Routes } from '@angular/router';
import { DEFAULT_RETURN_URL, authGuard } from './auth/auth.guard';
import { AgentsPage } from './pages/agents';
import { CompleteSignupPage } from './pages/complete-signup';
import { ConnectAgentPage } from './pages/connect-agent';
import { ForgotPage } from './pages/forgot';
import { InvitePage } from './pages/invite';
import { KeysPage } from './pages/keys';
import { LoginPage } from './pages/login';
import { NotesPage } from './pages/notes';
import { ProviderFinishPage } from './pages/provider-finish';
import { ProviderLinkPage } from './pages/provider-link';
import { ProviderReturnPage } from './pages/provider-return';
import { ResetPage } from './pages/reset';
import { SettingsPage } from './pages/settings';
import { SignupPage } from './pages/signup';
import { TeamPage } from './pages/team';
import { VerifyPage } from './pages/verify';
import { texts } from './texts';

/** To the notes, keeping the query except `token`: a mail token that reached a route the app has not (a wrong FrontendUrls) goes no further. */
function toNotes({ queryParams }: { queryParams: Params }) {
  const query = Object.fromEntries(Object.entries(queryParams).filter(([name]) => name !== 'token'));
  return inject(Router).createUrlTree([DEFAULT_RETURN_URL], { queryParams: query });
}

export const routes: Routes = [
  { path: '', pathMatch: 'full', redirectTo: toNotes },
  { path: 'login', component: LoginPage, title: texts.login.title },
  { path: 'forgot', component: ForgotPage, title: texts.forgot.title },
  { path: 'reset', component: ResetPage, title: texts.reset.title },
  { path: 'verify', component: VerifyPage, title: texts.verify.title },
  { path: 'invite', component: InvitePage, title: texts.invite.title },
  { path: 'signup', component: SignupPage, title: texts.signup.title },
  { path: 'complete-signup', component: CompleteSignupPage, title: texts.completeSignup.title },
  // Spec 0011: no guard. The return screen needs only its fragment, the other two their navigation state.
  { path: 'provider-return', component: ProviderReturnPage, title: texts.providerReturn.title },
  { path: 'provider-link', component: ProviderLinkPage, title: texts.providerLink.title },
  { path: 'provider-finish', component: ProviderFinishPage, title: texts.providerFinish.title },
  { path: 'notes', component: NotesPage, canActivate: [authGuard], title: texts.notes.title },
  { path: 'team', component: TeamPage, canActivate: [authGuard], title: texts.team.title },
  { path: 'keys', component: KeysPage, canActivate: [authGuard], title: texts.keys.title },
  // Spec 0023: no guard on the consent screen. An error is shown without a sign-in, and a request sends to /login itself.
  { path: 'connect-agent', component: ConnectAgentPage, title: texts.connectAgent.title },
  { path: 'agents', component: AgentsPage, canActivate: [authGuard], title: texts.agents.title },
  { path: 'settings', component: SettingsPage, canActivate: [authGuard], title: texts.settings.title },
  { path: '**', redirectTo: toNotes },
];
