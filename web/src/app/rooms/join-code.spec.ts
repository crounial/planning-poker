import { isWellFormedCode } from './join-code';

describe('isWellFormedCode', () => {
  it('accepts six characters from the alphabet', () => {
    expect(isWellFormedCode('ABC234')).toBe(true);
  });

  it.each(['', 'ABC23', 'ABC2345', 'ABC10O', 'abc234', 'ABC 23'])('rejects %j', (code) => {
    expect(isWellFormedCode(code)).toBe(false);
  });
});
