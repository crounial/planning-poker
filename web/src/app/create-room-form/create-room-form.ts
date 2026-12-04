import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import {
  AbstractControl,
  NonNullableFormBuilder,
  ReactiveFormsModule,
  ValidationErrors,
  Validators,
} from '@angular/forms';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ApiError, toApiError } from '../rooms/api-error';
import { customDeckProblem, parseCustomDeck } from '../rooms/custom-deck';
import { CreateRoomRequest, DeckKind } from '../rooms/models';
import { RoomsApi } from '../rooms/rooms-api';
import { SessionStore } from '../rooms/session-store';

function notBlank(control: AbstractControl<string>): ValidationErrors | null {
  return control.value.trim().length === 0 ? { required: true } : null;
}

@Component({
  selector: 'app-create-room-form',
  imports: [ReactiveFormsModule],
  templateUrl: './create-room-form.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CreateRoomForm {
  private readonly api = inject(RoomsApi);
  private readonly router = inject(Router);
  private readonly session = inject(SessionStore);
  private readonly fb = inject(NonNullableFormBuilder);

  protected readonly form = this.fb.group({
    name: ['', [notBlank, Validators.maxLength(100)]],
    displayName: ['', [notBlank, Validators.maxLength(50)]],
    deckKind: this.fb.control<DeckKind>('Fibonacci'),
    customDeck: [''],
    passphrase: ['', [Validators.minLength(4), Validators.maxLength(100)]],
  });

  protected readonly deckKind = toSignal(this.form.controls.deckKind.valueChanges, {
    initialValue: this.form.controls.deckKind.value,
  });
  protected readonly submitting = signal(false);
  protected readonly error = signal<ApiError | null>(null);
  protected readonly customDeckAttempted = signal(false);
  protected readonly customDeckMessage = signal<string | null>(null);

  protected invalid(name: 'name' | 'displayName' | 'passphrase'): boolean {
    const control = this.form.controls[name];
    return control.invalid && control.touched;
  }

  protected async submit(): Promise<void> {
    this.error.set(null);
    this.form.markAllAsTouched();

    const custom = this.deckKind() === 'Custom';
    const cards = custom ? parseCustomDeck(this.form.controls.customDeck.value) : [];
    const deckProblem = custom ? customDeckProblem(cards) : null;
    this.customDeckAttempted.set(true);
    this.customDeckMessage.set(deckProblem);

    if (this.form.invalid || deckProblem !== null) {
      return;
    }

    const value = this.form.getRawValue();
    const request: CreateRoomRequest = {
      name: value.name.trim(),
      displayName: value.displayName.trim(),
      deckKind: value.deckKind,
      ...(custom ? { customDeck: cards } : {}),
      ...(value.passphrase ? { passphrase: value.passphrase } : {}),
    };

    this.submitting.set(true);
    try {
      const session = await firstValueFrom(this.api.createRoom(request));
      this.session.remember(session);
      await this.router.navigate(['/r', session.code]);
    } catch (error) {
      this.error.set(toApiError(error));
    } finally {
      this.submitting.set(false);
    }
  }
}
