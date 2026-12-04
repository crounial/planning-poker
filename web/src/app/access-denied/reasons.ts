export type DenialReason =
  'not-member' | 'pending' | 'billing-manager' | 'blocked' | 'unavailable' | 'cancelled';

export interface DenialCopy {
  reason: DenialReason;
  title: string;
  paragraphs: string[];
  /** Whether "Try again" makes sense (the situation can change without the person doing anything else). */
  canRetry: boolean;
}

const KNOWN: readonly DenialReason[] = [
  'not-member',
  'pending',
  'billing-manager',
  'blocked',
  'unavailable',
  'cancelled',
];

/** Anything the address carries that is not a known reason is treated as "could not check". */
export function toReason(value: string | null | undefined): DenialReason {
  return KNOWN.find((reason) => reason === value) ?? 'unavailable';
}

/** The words on the access-denied page. `organization` and `login` may be unknown. */
export function describeDenial(
  value: string | null | undefined,
  organization: string | null,
  login: string | null | undefined,
): DenialCopy {
  const reason = toReason(value);
  const org = organization ?? 'the organization';
  const who = login ? ` You signed in as ${login}.` : '';
  switch (reason) {
    case 'not-member':
      return {
        reason,
        title: `You are not a member of ${org}`,
        paragraphs: [
          `Only members of ${org} on GitHub can use Planning Poker.${who}`,
          'Ask an organization owner to invite you, or sign in with a different account.',
        ],
        canRetry: false,
      };
    case 'pending':
      return {
        reason,
        title: 'Your invitation is still pending',
        paragraphs: [
          `You have been invited to ${org} but have not accepted yet.${who}`,
          'Accept the invitation on GitHub, then try again.',
        ],
        canRetry: true,
      };
    case 'billing-manager':
      return {
        reason,
        title: 'Billing managers cannot use this app',
        paragraphs: [
          `Your account manages billing for ${org} but is not a member.${who}`,
          'Ask an organization owner to add you as a member, or sign in with a different account.',
        ],
        canRetry: false,
      };
    case 'blocked':
      return {
        reason,
        title: `${org} did not allow this sign-in`,
        paragraphs: [
          'The organization may need to approve this app, or require SAML single sign-on first.',
          'Ask an organization owner for help, then try again.',
        ],
        canRetry: true,
      };
    case 'cancelled':
      return {
        reason,
        title: 'Sign-in cancelled',
        paragraphs: ['You chose not to authorize the app on GitHub, so nobody was signed in.'],
        canRetry: true,
      };
    default:
      return {
        reason,
        title: 'We could not check your membership',
        paragraphs: [
          'GitHub could not be reached or did not answer as expected. Nobody was signed in and nothing was changed.',
          'Try again in a moment.',
        ],
        canRetry: true,
      };
  }
}
