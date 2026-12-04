import { ChangeDetectionStrategy, Component, inject, input, output, signal } from '@angular/core';
import {
  AbstractControl,
  NonNullableFormBuilder,
  ReactiveFormsModule,
  ValidationErrors,
  Validators,
} from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { ApiError, toApiError } from '../rooms/api-error';
import { isWellFormedCode } from '../rooms/join-code';
import { JoinRole, ParticipantSession } from '../rooms/models';
import { RoomsApi, normalizeCode } from '../rooms/rooms-api';
import { SessionStore } from '../rooms/session-store';

function notBlank(control: AbstractControl<string>): ValidationErrors | null {
  return control.value.trim().length === 0 ? { required: true } : null;
}

function wellFormedCode(control: AbstractControl<string>): ValidationErrors | null {
  return isWellFormedCode(normalizeCode(control.value)) ? null : { code: true };
}

/**
 * Join form. With `fixedCode` set (the room page, from a shared link) the code is not asked for;
 * otherwise the user types it (the landing page). The host decides what happens after `joined`.
 */
@Component({
  selector: 'app-join-form',
  imports: [ReactiveFormsModule],
  templateUrl: './join-form.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class JoinForm {
  private readonly api = inject(RoomsApi);
  private readonly session = inject(SessionStore);
  private readonly fb = inject(NonNullableFormBuilder);

  readonly fixedCode = input<string | null>(null);
  readonly joined = output<ParticipantSession>();

  protected readonly form = this.fb.group({
    code: ['', [wellFormedCode]],
    displayName: ['', [notBlank, Validators.maxLength(50)]],
    role: this.fb.control<JoinRole>('Voter'),
    passphrase: ['', [Validators.maxLength(100)]],
  });

  protected readonly submitting = signal(false);
  protected readonly error = signal<ApiError | null>(null);

  protected invalid(name: 'code' | 'displayName'): boolean {
    const control = this.form.controls[name];
    return control.invalid && control.touched;
  }

  protected async submit(): Promise<void> {
    this.error.set(null);
    this.form.markAllAsTouched();

    const fixed = this.fixedCode();
    const needsCode = fixed === null;
    if (this.form.controls.displayName.invalid || (needsCode && this.form.controls.code.invalid)) {
      return;
    }

    const code = normalizeCode(fixed ?? this.form.controls.code.value);
    const value = this.form.getRawValue();

    this.submitting.set(true);
    try {
      const session = await firstValueFrom(
        this.api.joinRoom(code, {
          displayName: value.displayName.trim(),
          role: value.role,
          ...(value.passphrase ? { passphrase: value.passphrase } : {}),
        }),
      );
      this.session.remember(session);
      this.joined.emit(session);
    } catch (error) {
      this.error.set(toApiError(error));
    } finally {
      this.submitting.set(false);
    }
  }
}
