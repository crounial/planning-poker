import { ChangeDetectionStrategy, Component, inject, input, output, signal } from '@angular/core';
import {
  AbstractControl,
  NonNullableFormBuilder,
  ReactiveFormsModule,
  ValidationErrors,
  Validators,
} from '@angular/forms';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { ApiError, toApiError } from '../rooms/api-error';
import { isWellFormedCode } from '../rooms/join-code';
import { JoinRole, ParticipantSession } from '../rooms/models';
import { RoomsApi, normalizeCode } from '../rooms/rooms-api';

function wellFormedCode(control: AbstractControl<string>): ValidationErrors | null {
  return isWellFormedCode(normalizeCode(control.value)) ? null : { code: true };
}

/**
 * Join form. With `fixedCode` set (the room page, from a shared link) the code is not asked for;
 * otherwise the user types it (the landing page). The host decides what happens after `joined`.
 */
@Component({
  selector: 'app-join-form',
  imports: [ReactiveFormsModule, RouterLink],
  templateUrl: './join-form.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class JoinForm {
  private readonly api = inject(RoomsApi);
  protected readonly auth = inject(AuthService);
  private readonly fb = inject(NonNullableFormBuilder);

  readonly fixedCode = input<string | null>(null);
  readonly joined = output<ParticipantSession>();

  protected readonly form = this.fb.group({
    code: ['', [wellFormedCode]],
    role: this.fb.control<JoinRole>('Voter'),
    passphrase: ['', [Validators.maxLength(100)]],
  });

  protected readonly submitting = signal(false);
  protected readonly error = signal<ApiError | null>(null);

  protected invalid(name: 'code'): boolean {
    const control = this.form.controls[name];
    return control.invalid && control.touched;
  }

  protected async submit(): Promise<void> {
    this.error.set(null);
    this.form.markAllAsTouched();

    const fixed = this.fixedCode();
    const needsCode = fixed === null;
    if (needsCode && this.form.controls.code.invalid) {
      return;
    }

    const code = normalizeCode(fixed ?? this.form.controls.code.value);
    const value = this.form.getRawValue();

    this.submitting.set(true);
    try {
      const session = await firstValueFrom(
        this.api.joinRoom(code, {
          role: value.role,
          ...(value.passphrase ? { passphrase: value.passphrase } : {}),
        }),
      );
      this.joined.emit(session);
    } catch (error) {
      this.error.set(toApiError(error));
    } finally {
      this.submitting.set(false);
    }
  }
}
