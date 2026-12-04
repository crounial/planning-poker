import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { Router } from '@angular/router';
import { CreateRoomForm } from '../create-room-form/create-room-form';
import { JoinForm } from '../join-form/join-form';
import { ParticipantSession } from '../rooms/models';

@Component({
  selector: 'app-landing',
  imports: [CreateRoomForm, JoinForm],
  templateUrl: './landing.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class Landing {
  private readonly router = inject(Router);

  protected async onJoined(session: ParticipantSession): Promise<void> {
    await this.router.navigate(['/r', session.code]);
  }
}
