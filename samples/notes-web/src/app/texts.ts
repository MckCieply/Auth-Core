// Every text the person sees. A product changes the wording of the screens here, in one place.
// Texts that carry a number or a name are functions. Plain printable ASCII: texts.spec.ts checks it.

function minutesFrom(seconds: number): number {
  return Math.max(1, Math.ceil(seconds / 60));
}

function counted(count: number, one: string, many: string): string {
  return count === 1 ? `${count} ${one}` : `${count} ${many}`;
}

export const texts = {
  common: {
    email: 'Email',
    password: 'Password',
    newPassword: 'New password',
    repeatPassword: 'Repeat the password',
    passwordsDiffer: 'The two passwords are not the same.',
    somethingWrong: 'Something went wrong. Try again.',
    tryAgain: 'Try again',
    invalidLink: 'This link has expired or was already used.',
    askForNewLink: 'Ask for a new link',
    sendVerificationAgain: 'Send the verification link again',
    verificationSent: 'If this address needs confirming, we sent a new link.',
    waitSeconds: (seconds: number): string => `Wait ${counted(seconds, 'second', 'seconds')} before asking again.`,
    signInLink: 'Sign in.',
    backToSignIn: 'Back to sign in',
    cancel: 'Cancel',
    passwordRequired: 'Enter your password.',
  },

  // The bar above every screen. The keys are the notices of AuthService.
  notices: {
    unreachable: "Can't reach the server. Try again shortly.",
    tryLater: 'Try again shortly.',
    forbidden: "You don't have access to this.",
    dismiss: 'Dismiss',
    // A request limit (429 too_many_requests): the number is what the server said.
    tryAgainIn: (seconds: number): string => `Try again in ${seconds} s.`,
  },

  // The provider buttons (spec 0011). The names are the providers' own; the words around them say what the button does.
  providers: {
    names: { google: 'Google', microsoft: 'Microsoft', github: 'GitHub' } as Record<string, string>,
    either: 'Google, Microsoft or GitHub',
    continueWith: (name: string): string => `Continue with ${name}`,
    signUpWith: (name: string): string => `Sign up with ${name}`,
    acceptWith: (name: string): string => `Accept with ${name}`,
    confirmWith: (name: string): string => `Confirm with ${name}`,
    or: 'or',
  },

  login: {
    title: 'Sign in',
    submit: 'Sign in',
    forgot: 'Forgot your password?',
    wrongCredentials: 'Wrong email or password.',
    notVerified: 'Your email address is not confirmed yet.',
    noMembership: 'Your account does not belong to a company.',
    createAccount: 'Create an account',
    accountDeleted: 'Your account was deleted.',
    // Spec 0012: 401 session_required at a settings endpoint.
    sessionEnded: 'Your session ended. Sign in again.',
    companyDeleted: 'The company was deleted.',
    tooManyAttempts: (seconds: number): string =>
      `Too many attempts. Try again in ${counted(minutesFrom(seconds), 'minute', 'minutes')}.`,
  },

  forgot: {
    title: 'Forgot your password?',
    intro: 'Enter your email address and we will send you a link to choose a new password.',
    submit: 'Send the link',
    sent: 'If an account exists for this address, we sent a link.',
  },

  reset: {
    title: 'Choose a new password',
    submit: 'Change password',
    done: 'Password changed.',
    rules: {
      too_short: 'The password is too short.',
      requires_upper: 'The password needs an uppercase letter.',
      requires_lower: 'The password needs a lowercase letter.',
      requires_digit: 'The password needs a digit.',
    } as Record<string, string>,
    ruleOther: 'The password does not meet a rule.',
  },

  verify: {
    title: 'Confirm your email',
    working: 'Confirming your email...',
    done: 'Email confirmed.',
  },

  invite: {
    title: 'Join a company',
    loading: 'Opening your invitation...',
    joinPrefix: 'Join',
    joinMiddle: 'as',
    setsPassword: (email: string): string => `This sets the password for ${email}.`,
    submit: 'Join',
    alreadyMember: 'You are already a member of this company. Sign in to open it.',
    // Spec 0017: an address that has an account of any kind joins the company with that account; nothing it has is lost.
    existingAccount: (email: string, company: string): string =>
      `You already have an account with ${email}. Accepting adds ${company} to it; everything else stays as it is.`,
    accept: 'Accept the invitation',
    // Not the link texts of the other screens: a person cannot get a new invitation from this app, only from the company.
    invalid: 'This invitation has expired or was already used. Ask for a new one.',
  },

  signup: {
    title: 'Create an account',
    intro: 'Enter your email address and the name of your company. We will send you a link to finish.',
    introPrivate: 'Enter your email address. We will send you a link to finish.',
    kindLegend: 'Create an account for',
    kindOrganization: 'Organization',
    kindPrivate: 'Private person',
    companyName: 'Company name',
    submit: 'Create account',
    // The same sentence for every address: the answer must not tell whether the address has an account.
    sent: 'Check your inbox. We sent a message to this address.',
    closed: 'Sign-up is closed. To join a company, ask it for an invitation.',
    invalidRequest: 'Check the email address and the company name.',
    invalidRequestPrivate: 'Check the email address.',
  },

  completeSignup: {
    title: 'Finish creating your account',
    loading: 'Opening your sign-up...',
    setsPassword: (email: string): string => `This sets the password for ${email}.`,
    submit: 'Create company',
    submitPrivate: 'Create account',
    signUpAgain: 'Sign up again',
    alreadyRegistered: 'An account with this address already exists.',
    companyRequired: 'Enter the name of your company.',
    invalidRequest: 'Check the company name.',
    invalidRequestPrivate: 'Check the password.',
  },

  // Spec 0011: the screen a provider round trip comes back to. The ticket is never shown.
  providerReturn: {
    title: 'Signing in',
    working: 'Signing you in...',
    errors: {
      cancelled: 'Sign-in was cancelled.',
      invalid_state: 'The sign-in took too long or was started in another browser. Try again.',
      provider_unavailable: 'This way to sign in is not available.',
      provider_error: 'Google, Microsoft or GitHub could not sign you in. Try again.',
    } as Record<string, string>,
    invalidTicket: 'This sign-in took too long. Start again.',
    noAccount: 'You have no account. Ask your company for an invitation.',
    noEmail: 'Your Google, Microsoft or GitHub account has no email address we can use. Sign in with your password.',
    alreadyRegistered: 'An account with this address exists. Sign in with your password.',
    addressMismatch: 'Use the Google, Microsoft or GitHub account of the invited address, or open the invitation link again and choose a password.',
    alreadyMember: 'This account already belongs to a company.',
    // Spec 0017: an invitation for an address that has an account is accepted with the button on /invite, then the person signs in.
    alreadyRegisteredInvite: 'You already have an account with this address. Open the invitation link again, choose Accept the invitation, then sign in.',
    providerAlreadyLinked: 'This Google, Microsoft or GitHub account already signs in to another account.',
    invalidToken: 'This invitation has expired or was already used. Ask for a new one.',
  },

  providerLink: {
    title: 'Connect your account',
    intro: (email: string, provider = 'Google'): string =>
      `An account with ${email} exists. Enter its password once to connect ${provider}. After that ${provider} alone signs you in.`,
    introUnverified: (email: string, provider = 'Microsoft'): string =>
      `If you have an account with ${email}, enter its password once to connect ${provider}. If you do not, create an account with your email address.`,
    createAccount: 'Create an account',
    submit: 'Connect and sign in',
    wrongPassword: "Wrong password. No password yet? Use 'Forgot your password?' to set one.",
    // Spec 0012: one login per provider per account.
    providerInUse: (provider: string): string =>
      `This account already has a ${provider} account connected. Sign in with it or with your password.`,
  },

  providerFinish: {
    title: 'Finish creating your account',
    submit: 'Create account',
    alreadyRegistered: 'An account with this address already exists. Sign in with your password.',
  },

  notes: {
    title: 'Notes',
    signOut: 'Sign out',
    privateAccount: 'Private account',
    team: 'Team',
    settings: 'Settings',
    keys: 'API keys',
    agents: 'Agents',
    deleteAccount: 'Delete account',
    deleteWarning: 'This deletes your account and all your notes. It cannot be undone.',
    deleteConfirm: 'Delete my account',
    // The notes are deleted first (spec 0010): a wrong password then leaves the account without them, and the screen says so.
    wrongPassword: 'The password is wrong, so your account was not deleted. Your notes are already gone.',
    // Said next to every refusal that comes after the notes were deleted.
    notesGone: 'Your notes are already gone.',
    // The account moved into a company while the person was deleting it (an invitation was accepted in another tab).
    movedToCompany: 'Your account now belongs to a company, so it cannot be deleted here.',
    // Spec 0011: the provider confirmation of an account without a password did not hold (wrong account, too late, used).
    reauthFailed:
      'The confirmation did not work or took too long, so your account was not deleted. Your notes are already gone. Confirm again.',
    newNote: 'New note',
    add: 'Add note',
    empty: 'No notes yet.',
    tooLong: (max: number): string => `A note can be at most ${max} characters.`,
  },

  // Spec 0015: an account in more than one company (or a company and a personal space). The picker of the account bar.
  orgs: {
    label: 'Company',
    // The name of the personal space, whatever the server calls it.
    private: 'Private',
    gone: 'That company is no longer yours. The list is up to date.',
    // Spec 0016: the account's rights changed while a company was being created.
    changed: 'Your companies changed. The list is up to date.',
    // The bar, after a refresh found that another tab moved the session to another space.
    switchedInAnotherTab: (name: string): string => `Switched to ${name} in another tab.`,
    // Spec 0016: creating another company.
    limitReached: 'You have reached the limit of companies.',
    creationOff: 'Creating companies is turned off.',
    nameRule: 'Check the company name.',
    // The last entry of the picker and its small form.
    newCompany: 'New company...',
    newCompanyName: 'Name of the new company',
    createCompany: 'Create company',
    // Spec 0016: an account that is still in a company cannot be deleted; the names are those of GET /auth/orgs.
    companyMember: (names: string): string =>
      `You are still a member of ${names}. Delete those companies or ask their admins to remove you, then delete your account.`,
  },

  // Spec 0012: the settings screen. {Provider} is the provider's name, {email} the account's address.
  settings: {
    title: 'Settings',
    loading: 'Loading...',
    back: 'Back to the notes',
    methods: 'Sign-in methods',
    password: 'Password',
    set: 'Set',
    notSet: 'Not set',
    connected: 'Connected',
    connect: 'Connect',
    disconnect: 'Disconnect',
    disconnectBlocked: 'Set a password or connect another provider before you disconnect this one.',
    changePassword: 'Change password',
    currentPassword: 'Current password',
    currentRequired: 'Enter your current password.',
    wrongCurrent: 'The current password is wrong.',
    passwordChanged: 'Password changed.',
    setPassword: 'Set a password',
    sendLink: 'Send me a link',
    linkSent: 'Check your inbox: the link sets your password. Setting it signs you out everywhere.',
    connectedNow: (provider: string): string => `${provider} connected.`,
    disconnectedNow: (provider: string): string => `${provider} disconnected.`,
    lastLogin: 'Set a password or connect another provider first.',
    providerInUse: (provider: string): string => `You already have a ${provider} account connected. Disconnect it first.`,
    providerAlreadyLinked: (provider: string): string => `This ${provider} account belongs to another account.`,
    addressMismatch: (provider: string, email: string): string => `This ${provider} account has another address. Connect the one with ${email}.`,
    emailNotVerified: (provider: string): string => `${provider} has not verified this address.`,
    noEmail: (provider: string): string => `This ${provider} account has no email address we can use.`,
    invalidTicket: 'This took too long. Start again.',
    reauthFailed: 'The confirmation did not work or took too long. Confirm again.',
    wrongPassword: 'The password is wrong.',
    notFound: 'This sign-in method is no longer connected.',
    connectAgain: (provider: string): string => `Confirmed. Connect ${provider} again.`,
    disconnectAgain: (provider: string): string => `Confirmed. Disconnect ${provider} again.`,
    // The confirmation dialog.
    confirmTitle: "Confirm it's you",
    confirm: 'Confirm',
    noMethod: 'None of your sign-in methods can confirm here. Set a password first.',
  },

  team: {
    title: 'Team',
    loading: 'Loading...',
    back: 'Back to the notes',
    remove: 'Remove',
    // Spec 0015: removing a member deletes the account only when this company was its last space. A product's own team screen says the same.
    removeConfirm: 'This person loses access to this company. Their account is deleted if this company is their last.',
    permissionNotHeld: 'You cannot remove someone who holds more permissions than you.',
    lastManager: 'The company needs at least one person who manages its members.',
    cannotChangeSelf: 'You cannot remove yourself.',
    notAllowed: "You don't have access to this.",
    // Spec 0012: "Delete company", for a holder of org:delete.
    deleteCompany: 'Delete company',
    deleteCompanyWarning:
      'This deletes the company and all its notes. A member who has no other space loses the account too. It cannot be undone.',
    companyName: "Type the company's name",
    nameMismatch: "Type the company's name exactly.",
    permissionNotHeldDelete: 'A member has permissions you do not have, so you cannot delete the company.',
    wrongPassword: 'The password is wrong.',
    reauthFailed:
      'The confirmation did not work or took too long, so the company was not deleted. Its notes are already gone. Confirm again.',
    notesGone: "The company's notes are already gone.",
  },
  // Spec 0021: the company's API keys, for a member who holds keys:manage.
  keys: {
    title: 'API keys',
    loading: 'Loading...',
    back: 'Back to the notes',
    notAllowed: "You cannot manage this company's API keys.",
    active: 'Active',
    expired: 'Expired',
    revoked: 'Revoked',
    expires: (date: string): string => `Expires ${date}`,
    created: (date: string): string => `Created ${date}`,
    madeBy: (who: string): string => `Made by ${who}`,
    you: 'You',
    formerMember: 'A former member',
    operator: 'The operator',
    revoke: 'Revoke',
    revokeConfirm: 'Programs that use this key stop working within 30 seconds.',
    createTitle: 'Create a key',
    label: 'Name',
    permissions: 'Permissions',
    days: 'Lifetime in days',
    onlyYours: 'A key can do only what you can do.',
    create: 'Create',
    limitReached: 'This company has the most active keys it may have. Revoke one first.',
    copyNow: 'Copy this key now. You will not see it again.',
    newKey: 'The new key',
    copy: 'Copy',
    copied: 'Copied.',
    copyFailed: 'Select the key and copy it by hand.',
    done: 'Done',
    invalidLabel: 'Give the key a name of 1 to 100 characters, with no space at the start or the end.',
    invalidPermissions: 'Choose at least one permission.',
    invalidLifetime: (max: number): string => `Choose a lifetime from 1 to ${max} days.`,
    permissionNotHeld: 'You can only give a key permissions you have yourself.',
  },
  // Spec 0023: the consent screen of an agent.
  connectAgent: {
    title: 'Connect an agent',
    loading: 'Loading the request...',
    asks: (name: string): string => `${name} asks for access to your notes.`,
    unverified: 'Unverified.',
    verifiedAt: (host: string): string => `Verified site: ${host}`,
    answersTo: (host: string): string => `The answer goes to ${host}.`,
    local: 'Approve only if you just started this from a program on this computer.',
    server: (resource: string): string => `MCP server: ${resource}`,
    company: 'Company',
    personal: 'Your private space',
    permissions: 'Permissions',
    notHeld: "You don't have this permission here",
    approve: 'Approve',
    deny: 'Deny',
    chooseOne: 'Choose at least one permission.',
    noMembership: 'You are no longer a member of this company. Choose another one.',
    permissionNotHeld: 'You no longer have one of these permissions here. Check the list again.',
    expired: 'This request has expired or was started elsewhere. Start again from the agent.',
    errors: {
      invalid_client: 'This agent is not registered here, or it was removed. Register it again in the agent.',
      invalid_redirect_uri: 'The agent asked to send the answer to an address it did not register. Nothing was approved.',
      unsupported_response_type: 'The agent asked in a way this service does not support. Nothing was approved.',
      invalid_request: "The agent's request was incomplete. Nothing was approved. Start again from the agent.",
      invalid_target: 'The agent asked for a server this service does not protect. Nothing was approved.',
      invalid_scope: 'The agent asked for permissions this service does not have. Nothing was approved.',
      temporarily_unavailable: 'Agents cannot be connected right now. Try again later.',
      login_required: 'The agent tried to connect without asking you. Start again from the agent.',
      unknown: "The agent's request could not be handled. Nothing was approved. Start again from the agent.",
    } as Record<string, string>,
  },
  // Spec 0023: the agents a person connected, and those of the company.
  agents: {
    title: 'Connected agents',
    loading: 'Loading the agents...',
    yours: 'Your agents',
    company: 'Agents in this company',
    none: 'No agents are connected.',
    unverified: 'Unverified',
    member: (email: string): string => `Connected by ${email}`,
    since: (date: string): string => `Connected on ${date}`,
    lastUsed: (date: string): string => `Last used on ${date}`,
    neverUsed: 'Not used yet',
    ends: (date: string): string => `Ends on ${date}`,
    disconnect: 'Disconnect',
    disconnectConfirm: 'The agent can no longer renew its access. A token it already holds stops within 10 minutes.',
    back: 'Back to the notes',
  },
};
