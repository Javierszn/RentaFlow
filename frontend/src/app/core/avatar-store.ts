import { Injectable, computed, effect, inject, signal } from '@angular/core';
import { ApiService } from './api.service';
import { AuthService } from './auth.service';

@Injectable({ providedIn: 'root' })
export class AvatarStore {
  private readonly auth = inject(AuthService);
  private readonly api = inject(ApiService);
  private readonly image = signal<string | null>(null);
  readonly url = this.image.asReadonly();
  private readonly revision = computed(() => {
    const profile = this.auth.profile();
    return profile?.hasAvatar ? profile.userId + ':' + this.auth.avatarRevision() : null;
  });

  constructor() {
    effect(onCleanup => {
      const revision = this.revision();
      this.image.set(null);
      if (!revision) return;
      let url: string | undefined;
      const subscription = this.api.avatar().subscribe({
        next: blob => {
          if (blob.type !== 'image/jpeg' && blob.type !== 'image/png') return;
          url = URL.createObjectURL(blob);
          this.image.set(url);
        },
        error: () => this.image.set(null),
      });
      onCleanup(() => {
        subscription.unsubscribe();
        if (url) URL.revokeObjectURL(url);
      });
    });
  }
}

