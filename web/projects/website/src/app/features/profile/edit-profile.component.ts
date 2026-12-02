import { Component, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { AuthService } from '../../core/services/auth.service';
import { LanguageService } from '../../core/services/language.service';
import { BottomNavComponent } from '../../core/components/bottom-nav/bottom-nav.component';

// تعديل حسابي — the design's edit profile page (edit profile.png),
// adapted for web: centered form column. Name + email save through
// PUT /api/v1/me (same as the old home profile form); the phone stays
// locked (no phone-change endpoint exists); password changes through
// PUT /api/v1/me/password; deleting the account uses DELETE /api/v1/me
// with the password (soft delete, backend already supports it).
@Component({
  selector: 'app-edit-profile',
  standalone: true,
  imports: [ReactiveFormsModule, RouterLink, BottomNavComponent],
  template: `
    <div class="edit-page" [attr.dir]="lang.isAr() ? 'rtl' : 'ltr'">
      <header class="page-head">
        <a routerLink="/profile" class="back-btn" [attr.aria-label]="lang.t('back')">‹</a>
        <h1 class="page-title">{{ lang.t('profile_edit_title') }}</h1>
        <span class="head-spacer"></span>
      </header>

      <!-- Avatar -->
      <div class="avatar-block">
        <div class="avatar-large">
          @if (avatarPreview() || auth.currentUser()?.avatarUrl) {
            <img [src]="avatarPreview() ?? auth.currentUser()!.avatarUrl" [alt]="lang.t('profile_photo')" />
          } @else {
            <span>{{ auth.currentUser()?.name?.charAt(0) || '👤' }}</span>
          }
        </div>
        <input
          #avatarInput
          class="visually-hidden"
          type="file"
          accept="image/png,image/jpeg,image/webp"
          (change)="onAvatarSelected($event)"
        />
        <button type="button" class="text-link" (click)="avatarInput.click()">
          {{ lang.t('profile_change_photo') }} ‹
        </button>
        @if (selectedAvatar()) {
          <button type="button" class="btn btn-black" [disabled]="isUploadingAvatar()" (click)="saveAvatar()">
            {{ isUploadingAvatar() ? lang.t('profile_uploading') : lang.t('profile_save_photo') }}
          </button>
        }
        @if (avatarError()) {
          <p class="form-message form-error" role="alert">{{ lang.t(avatarError()!) }}</p>
        }
        @if (avatarSaved()) {
          <p class="form-message form-success" role="status">{{ lang.t('profile_upload_success') }}</p>
        }
      </div>

      <form class="edit-form" [formGroup]="profileForm" (ngSubmit)="saveProfile()" novalidate>
        <label class="form-field">
          <span>{{ lang.t('profile_name') }}</span>
          <input type="text" formControlName="name" autocomplete="name" maxlength="150" />
          @if (profileForm.controls.name.touched && profileForm.controls.name.hasError('required')) {
            <small class="field-error">{{ lang.t('profile_name_required') }}</small>
          } @else if (profileForm.controls.name.touched && profileForm.controls.name.hasError('maxlength')) {
            <small class="field-error">{{ lang.t('profile_name_max') }}</small>
          }
        </label>

        <div class="form-field">
          <span>{{ lang.t('profile_phone') }}</span>
          <div class="locked-field">
            <strong dir="ltr">{{ auth.currentUser()?.phone }}</strong>
            <small>{{ lang.t('profile_phone_locked_hint') }}</small>
          </div>
        </div>

        <label class="form-field">
          <span>{{ lang.t('profile_email') }}</span>
          <input type="email" formControlName="email" autocomplete="email" inputmode="email" dir="ltr" maxlength="254" />
          @if (profileForm.controls.email.touched && profileForm.controls.email.invalid) {
            <small class="field-error">{{ lang.t('profile_email_invalid') }}</small>
          }
        </label>

        <!-- Password: masked row; changing it opens its own small form -->
        <div class="form-field">
          <span>{{ lang.t('profile_password_label') }}</span>
          <div class="locked-field password-row">
            <strong dir="ltr">••••••••</strong>
            <button type="button" class="text-link" (click)="showPasswordForm.set(!showPasswordForm())">
              {{ lang.t('profile_password_change') }}
            </button>
          </div>
          @if (showPasswordForm()) {
            <div class="password-form">
              <p class="field-hint">{{ lang.t('profile_password_hint') }}</p>
              <label class="form-field">
                <span>{{ lang.t('profile_password_current') }}</span>
                <input type="password" formControlName="currentPassword" autocomplete="current-password" />
              </label>
              <label class="form-field">
                <span>{{ lang.t('profile_password_new') }}</span>
                <input type="password" formControlName="newPassword" autocomplete="new-password" />
              </label>
              <label class="form-field">
                <span>{{ lang.t('profile_password_confirm') }}</span>
                <input type="password" formControlName="confirmPassword" autocomplete="new-password" />
              </label>
              @if (passwordError()) {
                <p class="form-message form-error" role="alert">{{ lang.t(passwordError()!) }}</p>
              }
              @if (passwordSaved()) {
                <p class="form-message form-success" role="status">{{ lang.t('profile_password_saved') }}</p>
              }
              <button type="button" class="btn btn-black" [disabled]="isSavingPassword()" (click)="savePassword()">
                {{ isSavingPassword() ? lang.t('profile_saving') : lang.t('profile_save') }}
              </button>
            </div>
          }
        </div>

        @if (profileError()) {
          <p class="form-message form-error" role="alert">{{ lang.t(profileError()!) }}</p>
        }
        @if (profileSaved()) {
          <p class="form-message form-success" role="status">{{ lang.t('profile_save_success') }}</p>
        }

        <button type="submit" class="btn btn-black btn-wide" [disabled]="isSavingProfile()">
          {{ isSavingProfile() ? lang.t('profile_saving') : lang.t('profile_save') }}
        </button>
      </form>

      <!-- Delete account -->
      <section class="delete-block">
        @if (!showDeleteConfirm()) {
          <button type="button" class="btn btn-delete" (click)="showDeleteConfirm.set(true)">
            {{ lang.t('profile_delete_title') }}
          </button>
        } @else {
          <p class="delete-warning" role="alert">{{ lang.t('profile_delete_warning') }}</p>
          <label class="form-field">
            <span>{{ lang.t('profile_password_label') }}</span>
            <input
              type="password"
              autocomplete="current-password"
              [value]="deletePassword()"
              (input)="deletePassword.set($any($event.target).value)"
            />
          </label>
          @if (deleteError()) {
            <p class="form-message form-error" role="alert">{{ lang.t('profile_delete_error') }}</p>
          }
          <div class="button-row">
            <button type="button" class="btn btn-delete" [disabled]="isDeleting() || !deletePassword()" (click)="deleteAccount()">
              {{ lang.t('profile_delete_confirm') }}
            </button>
            <button type="button" class="btn btn-outline-coral" [disabled]="isDeleting()" (click)="showDeleteConfirm.set(false)">
              {{ lang.t('profile_cancel') }}
            </button>
          </div>
        }
      </section>

      <app-bottom-nav activeNav="profile" />
    </div>
  `,
  styles: [`
    :host {
      display: block;
      background-color: #f8f9fa;
      min-height: 100vh;
      font-family: 'Cairo', system-ui, -apple-system, sans-serif;
    }

    .edit-page {
      max-width: 720px;
      margin: 0 auto;
      padding: 1.25rem 1rem 7rem;
      box-sizing: border-box;
      display: flex;
      flex-direction: column;
      gap: 1.25rem;
    }

    .page-head {
      display: flex;
      align-items: center;
      justify-content: space-between;
    }

    .back-btn {
      background: none;
      border: none;
      cursor: pointer;
      color: #eb5757;
      font-size: 1.8rem;
      font-weight: 800;
      text-decoration: none;
      line-height: 1;
      padding: 0.25rem 0.5rem;
    }

    .page-title {
      font-size: 1.5rem;
      font-weight: 850;
      color: #eb5757;
      margin: 0;
      text-align: center;
      flex: 1;
    }

    .head-spacer {
      width: 40px;
    }

    .avatar-block {
      display: flex;
      flex-direction: column;
      align-items: center;
      gap: 0.6rem;
    }

    .avatar-large {
      width: 120px;
      height: 120px;
      border-radius: 16px;
      background: #ffe4e6;
      color: #111827;
      display: flex;
      align-items: center;
      justify-content: center;
      font-size: 3rem;
      font-weight: 800;
      border: 2px solid #eb5757;
      overflow: hidden;
    }

    .avatar-large img {
      width: 100%;
      height: 100%;
      object-fit: cover;
      display: block;
    }

    .text-link {
      background: none;
      border: none;
      cursor: pointer;
      color: #eb5757;
      font: inherit;
      font-weight: 800;
      padding: 0;
    }

    .visually-hidden {
      position: absolute;
      width: 1px;
      height: 1px;
      overflow: hidden;
      clip: rect(0, 0, 0, 0);
      white-space: nowrap;
    }

    .edit-form {
      display: flex;
      flex-direction: column;
      gap: 1rem;
    }

    .form-field {
      display: flex;
      flex-direction: column;
      gap: 0.4rem;
      font-weight: 800;
      color: #111827;
    }

    .form-field input {
      width: 100%;
      padding: 0.8rem 1rem;
      border: 1px solid #e5e7eb;
      border-radius: 12px;
      font: inherit;
      font-weight: 400;
      background: #fff;
      box-sizing: border-box;
    }

    .locked-field {
      background: #fff;
      border: 1px solid #e5e7eb;
      border-radius: 12px;
      padding: 0.8rem 1rem;
      display: flex;
      flex-direction: column;
      gap: 0.2rem;
    }

    .locked-field small {
      color: #6b7280;
      font-weight: 400;
      font-size: 0.8rem;
    }

    .password-row {
      flex-direction: row;
      align-items: center;
      justify-content: space-between;
    }

    .password-form {
      margin-top: 0.75rem;
      background: #fff;
      border: 1px solid #f1f5f9;
      border-radius: 16px;
      padding: 1rem;
      display: flex;
      flex-direction: column;
      gap: 0.9rem;
    }

    .field-hint {
      margin: 0;
      color: #6b7280;
      font-weight: 400;
      font-size: 0.85rem;
      line-height: 1.7;
    }

    .field-error {
      color: #991b1b;
      font-weight: 700;
      font-size: 0.85rem;
    }

    .form-message {
      margin: 0;
      padding: 0.75rem 1rem;
      border-radius: 12px;
      font-weight: 800;
      line-height: 1.7;
    }

    .form-error {
      background: #fef2f2;
      color: #991b1b;
    }

    .form-success {
      background: #ecfdf5;
      color: #065f46;
    }

    .btn {
      padding: 0.85rem 1.5rem;
      border-radius: 999px;
      font: inherit;
      font-weight: 800;
      cursor: pointer;
    }

    .btn:disabled {
      opacity: 0.55;
      cursor: not-allowed;
    }

    .btn-black {
      border: 0;
      background: #111827;
      color: #fff;
      align-self: flex-start;
    }

    .btn-wide {
      width: 100%;
      align-self: stretch;
      font-size: 1.05rem;
    }

    .btn-outline-coral {
      border: 1px solid #eb5757;
      background: #fff;
      color: #eb5757;
    }

    .delete-block {
      display: flex;
      flex-direction: column;
      gap: 0.9rem;
    }

    .btn-delete {
      width: 100%;
      border: 2px solid #eb5757;
      background: #fef2f2;
      color: #eb5757;
      font-size: 1.05rem;
    }

    .delete-warning {
      margin: 0;
      padding: 1rem 1.25rem;
      border-radius: 12px;
      background: #fef2f2;
      color: #991b1b;
      font-weight: 800;
      line-height: 1.8;
    }

    .button-row {
      display: flex;
      gap: 0.75rem;
      flex-wrap: wrap;
    }
  `],
})
export class EditProfileComponent {
  protected readonly lang = inject(LanguageService);
  protected readonly auth = inject(AuthService);
  private readonly fb = inject(FormBuilder);
  private readonly router = inject(Router);

  protected readonly profileForm = this.fb.nonNullable.group({
    name: [this.auth.currentUser()?.name ?? '', [Validators.required, Validators.maxLength(150)]],
    email: [this.auth.currentUser()?.email ?? '', [Validators.required, Validators.email, Validators.maxLength(254)]],
    currentPassword: [''],
    newPassword: [''],
    confirmPassword: [''],
  });

  protected readonly isSavingProfile = signal(false);
  protected readonly profileError = signal<string | null>(null);
  protected readonly profileSaved = signal(false);

  protected readonly selectedAvatar = signal<File | null>(null);
  protected readonly avatarPreview = signal<string | null>(null);
  protected readonly isUploadingAvatar = signal(false);
  protected readonly avatarError = signal<string | null>(null);
  protected readonly avatarSaved = signal(false);

  protected readonly showPasswordForm = signal(false);
  protected readonly isSavingPassword = signal(false);
  protected readonly passwordError = signal<string | null>(null);
  protected readonly passwordSaved = signal(false);

  protected readonly showDeleteConfirm = signal(false);
  protected readonly deletePassword = signal('');
  protected readonly isDeleting = signal(false);
  protected readonly deleteError = signal<string | null>(null);

  protected onAvatarSelected(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;

    this.avatarError.set(null);
    this.avatarSaved.set(false);
    if (!file.type.startsWith('image/') || file.size > 10 * 1024 * 1024) {
      this.selectedAvatar.set(null);
      this.avatarPreview.set(null);
      this.avatarError.set('profile_invalid_photo');
      return;
    }

    this.selectedAvatar.set(file);
    const reader = new FileReader();
    reader.onload = () => this.avatarPreview.set(typeof reader.result === 'string' ? reader.result : null);
    reader.onerror = () => {
      this.avatarPreview.set(null);
      this.avatarError.set('profile_invalid_photo');
    };
    reader.readAsDataURL(file);
  }

  protected saveAvatar(): void {
    const file = this.selectedAvatar();
    if (!file || this.isUploadingAvatar()) return;

    this.isUploadingAvatar.set(true);
    this.avatarError.set(null);
    this.avatarSaved.set(false);
    this.auth.uploadAvatar(file).subscribe({
      next: (response) => {
        this.isUploadingAvatar.set(false);
        if (!response.success || !response.data?.avatarUrl) {
          this.avatarError.set('profile_upload_error');
          return;
        }
        this.selectedAvatar.set(null);
        this.avatarPreview.set(null);
        this.avatarSaved.set(true);
      },
      error: () => {
        this.isUploadingAvatar.set(false);
        this.avatarError.set('profile_upload_error');
      },
    });
  }

  protected saveProfile(): void {
    if (this.isSavingProfile()) return;
    if (this.profileForm.controls.name.invalid || this.profileForm.controls.email.invalid) {
      this.profileForm.controls.name.markAsTouched();
      this.profileForm.controls.email.markAsTouched();
      return;
    }

    const values = this.profileForm.getRawValue();
    this.isSavingProfile.set(true);
    this.profileError.set(null);
    this.profileSaved.set(false);
    this.auth.updateProfile({ username: values.name.trim(), email: values.email.trim() }).subscribe({
      next: (response) => {
        this.isSavingProfile.set(false);
        if (!response.success) {
          this.profileError.set(this.profileSaveErrorKey(response));
          return;
        }
        this.profileSaved.set(true);
      },
      error: (error: unknown) => {
        this.isSavingProfile.set(false);
        this.profileError.set(this.profileSaveErrorKey(error));
      },
    });
  }

  protected savePassword(): void {
    if (this.isSavingPassword()) return;
    const values = this.profileForm.getRawValue();
    this.passwordError.set(null);
    this.passwordSaved.set(false);
    if (!values.currentPassword || !values.newPassword || !values.confirmPassword) {
      this.passwordError.set('profile_password_error');
      return;
    }
    if (values.newPassword !== values.confirmPassword) {
      this.passwordError.set('profile_password_mismatch');
      return;
    }
    this.isSavingPassword.set(true);
    this.auth.changePassword(values.currentPassword, values.newPassword).subscribe({
      next: (response) => {
        this.isSavingPassword.set(false);
        if (!response.success) {
          this.passwordError.set('profile_password_error');
          return;
        }
        this.passwordSaved.set(true);
        this.profileForm.controls.currentPassword.setValue('');
        this.profileForm.controls.newPassword.setValue('');
        this.profileForm.controls.confirmPassword.setValue('');
      },
      error: () => {
        this.isSavingPassword.set(false);
        this.passwordError.set('profile_password_error');
      },
    });
  }

  protected deleteAccount(): void {
    if (this.isDeleting() || !this.deletePassword()) return;
    this.isDeleting.set(true);
    this.deleteError.set(null);
    this.auth.deleteAccount(this.deletePassword()).subscribe({
      next: (response) => {
        this.isDeleting.set(false);
        if (!response.success) {
          this.deleteError.set('profile_delete_error');
          return;
        }
        this.auth.logout();
        void this.router.navigate(['/auth/welcome']);
      },
      error: () => {
        this.isDeleting.set(false);
        this.deleteError.set('profile_delete_error');
      },
    });
  }

  private profileSaveErrorKey(error: unknown): string {
    if (typeof error === 'object' && error !== null) {
      const envelope = error as {
        errors?: { code?: string }[];
        error?: { errors?: { code?: string }[] };
      };
      const errors = envelope.error?.errors ?? envelope.errors ?? [];
      if (errors.some((item) => item.code === 'EMAIL_EXISTS')) return 'profile_email_exists';
    }
    return 'profile_save_error';
  }
}
