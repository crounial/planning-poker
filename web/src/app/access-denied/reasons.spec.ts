import { describeDenial, toReason } from './reasons';

describe('access denied wording', () => {
  it('knows the reasons the server sends and treats anything else as "could not check"', () => {
    expect(toReason('not-member')).toBe('not-member');
    expect(toReason('pending')).toBe('pending');
    expect(toReason('billing-manager')).toBe('billing-manager');
    expect(toReason('blocked')).toBe('blocked');
    expect(toReason('cancelled')).toBe('cancelled');
    expect(toReason('unavailable')).toBe('unavailable');
    expect(toReason('<script>')).toBe('unavailable');
    expect(toReason(undefined)).toBe('unavailable');
  });

  it('names the organization and the account that was refused', () => {
    const copy = describeDenial('not-member', 'fake-org', 'grace');

    expect(copy.title).toBe('You are not a member of fake-org');
    expect(copy.paragraphs.join(' ')).toContain('You signed in as grace.');
    expect(copy.canRetry).toBe(false);
  });

  it('copes with an unknown organization and login', () => {
    const copy = describeDenial('not-member', null, undefined);

    expect(copy.title).toBe('You are not a member of the organization');
    expect(copy.paragraphs.join(' ')).not.toContain('signed in as');
  });

  it.each([
    ['pending', 'invitation is still pending', true],
    ['billing-manager', 'Billing managers', false],
    ['blocked', 'did not allow', true],
    ['cancelled', 'cancelled', true],
    ['unavailable', 'could not check', true],
  ])('explains %s', (reason, words, canRetry) => {
    const copy = describeDenial(reason, 'fake-org', 'grace');

    expect(`${copy.title} ${copy.paragraphs.join(' ')}`.toLowerCase()).toContain(
      words.toLowerCase(),
    );
    expect(copy.canRetry).toBe(canRetry);
  });
});
