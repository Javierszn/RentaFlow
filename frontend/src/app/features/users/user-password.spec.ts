import { FormControl } from '@angular/forms';
import { describe, expect, it } from 'vitest';
import { userPassword } from './user-password';

describe('userPassword', () => {
  it.each(['x'.repeat(12), 'x'.repeat(72), 'ñ'.repeat(36)])('accepts a password within both limits', password => {
    expect(userPassword(new FormControl(password))).toBeNull();
  });

  it.each(['x'.repeat(11), 'ñ'.repeat(37), 'x'.repeat(12) + '\0'])('rejects an invalid password', password => {
    expect(userPassword(new FormControl(password))).toEqual({ userPassword: true });
  });
});
