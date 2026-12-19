import { ValidatorFn } from '@angular/forms';

export const userPassword: ValidatorFn = control => {
  const value: unknown = control.value;
  return typeof value === 'string' && value.length >= 12 &&
    new TextEncoder().encode(value).length <= 72 && !value.includes('\0')
    ? null
    : { userPassword: true };
};
