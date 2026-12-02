import { Injectable, computed, inject, signal } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable, catchError, finalize, map, of, shareReplay, tap } from 'rxjs';
import { ApiResponse } from '../models/api-response.model';
import {
  AuthTokens,
  ForgotPasswordRequest,
  LoginRequest,
  LoginResponse,
  RegisterCompanyRequest,
  RegisterIndividualRequest,
  RegisterResponse,
  ResetPasswordRequest,
  VerifyResetCodeResponse,
  UpdateProfileRequest,
  UpdateProfileResponse,
  VerifyResetCodeRequest,
  UserProfile,
  VerifyOtpRequest,
  ResendOtpRequest,
} from '../models/auth.models';

export interface NafathStartDto {
  requestId: string;
  randomNumber: string;
  expiresInSeconds: number;
}

export interface NafathStatusDto {
  status: string;
}

@Injectable({
  providedIn: 'root',
})
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = '/api/v1/auth';

  private readonly _currentUser = signal<UserProfile | null>(this.loadStoredUser());
  readonly currentUser = this._currentUser.asReadonly();
  readonly isAuthenticated = computed(() => !!this._currentUser());

  registerIndividual(req: RegisterIndividualRequest): Observable<ApiResponse<RegisterResponse>> {
    return this.http.post<ApiResponse<RegisterResponse>>(`${this.baseUrl}/register/individual`, req);
  }

  registerCompany(req: RegisterCompanyRequest): Observable<ApiResponse<RegisterResponse>> {
    return this.http.post<ApiResponse<RegisterResponse>>(`${this.baseUrl}/register/company`, req);
  }

  verifyOtp(req: VerifyOtpRequest): Observable<ApiResponse<LoginResponse>> {
    return this.http.post<ApiResponse<LoginResponse>>(`${this.baseUrl}/otp/verify`, req).pipe(
      tap((res) => {
        if (res.success && res.data) {
          this.handleAuthSuccess(res.data);
        }
      })
    );
  }

  resendOtp(req: ResendOtpRequest): Observable<ApiResponse<null>> {
    return this.http.post<ApiResponse<null>>(`${this.baseUrl}/otp/resend`, req);
  }

  forgotPassword(req: ForgotPasswordRequest): Observable<ApiResponse<null>> {
    return this.http.post<ApiResponse<null>>(`${this.baseUrl}/password/forgot`, req);
  }

  verifyResetCode(req: VerifyResetCodeRequest): Observable<ApiResponse<VerifyResetCodeResponse>> {
    return this.http.post<ApiResponse<VerifyResetCodeResponse>>(`${this.baseUrl}/password/verify-otp`, req);
  }

  resetPassword(req: ResetPasswordRequest): Observable<ApiResponse<null>> {
    return this.http.post<ApiResponse<null>>(`${this.baseUrl}/password/reset`, req);
  }

  login(req: LoginRequest): Observable<ApiResponse<LoginResponse>> {
    return this.http.post<ApiResponse<LoginResponse>>(`${this.baseUrl}/login`, req).pipe(
      tap((res) => {
        if (res.success && res.data) {
          this.handleAuthSuccess(res.data);
        }
      })
    );
  }

  refreshProfile(): Observable<ApiResponse<UserProfile>> {
    return this.http.get<ApiResponse<UserProfile>>('/api/v1/me').pipe(
      tap((res) => {
        if (res.success && res.data) this.saveCurrentUser(res.data);
      })
    );
  }

  updateProfile(request: UpdateProfileRequest): Observable<ApiResponse<UpdateProfileResponse | null>> {
    return this.http.put<ApiResponse<UpdateProfileResponse | null>>('/api/v1/me', request).pipe(
      tap((res) => {
        const user = this._currentUser();
        if (res.success && user) {
          // A changed email is unverified until its own OTP is confirmed
          // (see backend User.UpdateProfile); don't keep the old verified flag.
          this.saveCurrentUser({
            ...user,
            name: request.username.trim(),
            email: request.email.trim().toLowerCase(),
            emailVerified: res.data?.emailVerificationRequired ? false : user.emailVerified,
          });
        }
      })
    );
  }

  uploadAvatar(file: File): Observable<ApiResponse<{ avatarUrl: string }>> {
    const formData = new FormData();
    formData.append('file', file, file.name);
    return this.http.post<ApiResponse<{ avatarUrl: string }>>('/api/v1/me/avatar', formData).pipe(
      tap((res) => {
        const user = this._currentUser();
        if (res.success && res.data?.avatarUrl && user) {
          this.saveCurrentUser({ ...user, avatarUrl: res.data.avatarUrl });
        }
      })
    );
  }

  /** Change password while logged in: PUT /api/v1/me/password. */
  changePassword(currentPassword: string, newPassword: string): Observable<ApiResponse<null>> {
    return this.http.put<ApiResponse<null>>('/api/v1/me/password', { currentPassword, newPassword });
  }

  /** Delete my account (soft delete): DELETE /api/v1/me with the password. */
  deleteAccount(password: string): Observable<ApiResponse<null>> {
    return this.http.delete<ApiResponse<null>>('/api/v1/me', { body: { password } });
  }

  /** Nafath verification: POST /api/v1/me/kyc/nafath/start. */
  startNafath(): Observable<ApiResponse<NafathStartDto | null>> {
    return this.http.post<ApiResponse<NafathStartDto | null>>('/api/v1/me/kyc/nafath/start', {});
  }

  /** Nafath verification status: GET /api/v1/me/kyc/nafath/status?requestId=. */
  getNafathStatus(requestId: string): Observable<ApiResponse<NafathStatusDto | null>> {
    return this.http.get<ApiResponse<NafathStatusDto | null>>('/api/v1/me/kyc/nafath/status', {
      params: { requestId },
    });
  }

  logout(): void {
    const refreshToken = this.getRefreshToken();
    if (refreshToken) {
      this.http.post(`${this.baseUrl}/logout`, { refreshToken }).subscribe({
        error: () => {},
      });
    }
    this.clearAuth();
  }

  /**
   * Rotates the session via POST /api/v1/auth/refresh (the backend already
   * supports this; the frontend previously stored the refresh token but
   * never called it). Concurrent callers share one in-flight refresh, so a
   * rotated refresh token is never spent twice. Emits true only when a new
   * access token was stored; the interceptor logs the user out on false.
   */
  private refreshInFlight: Observable<boolean> | null = null;

  refreshAccessToken(): Observable<boolean> {
    if (this.refreshInFlight) return this.refreshInFlight;
    const refreshToken = this.getRefreshToken();
    if (!refreshToken) return of(false);
    const request$ = this.http
      .post<ApiResponse<LoginResponse>>(`${this.baseUrl}/refresh`, { refreshToken })
      .pipe(
        tap((res) => {
          if (res.success && res.data) {
            if (res.data.accessToken) {
              localStorage.setItem('etamid_access_token', res.data.accessToken);
            }
            if (res.data.refreshToken) {
              localStorage.setItem('etamid_refresh_token', res.data.refreshToken);
            }
            if (res.data.user) {
              // Merge over the stored profile so a refresh never drops
              // fields the refresh payload does not carry.
              const current = this._currentUser();
              this.saveCurrentUser(current ? { ...current, ...res.data.user } : res.data.user);
            }
          }
        }),
        map((res) => !!(res.success && res.data?.accessToken)),
        catchError(() => of(false)),
        finalize(() => {
          this.refreshInFlight = null;
        }),
        shareReplay(1)
      );
    this.refreshInFlight = request$;
    return request$;
  }

  private saveCurrentUser(user: UserProfile): void {
    localStorage.setItem('etamid_user', JSON.stringify(user));
    this._currentUser.set(user);
  }

  getAccessToken(): string | null {
    return localStorage.getItem('etamid_access_token');
  }

  getRefreshToken(): string | null {
    return localStorage.getItem('etamid_refresh_token');
  }

  private handleAuthSuccess(response: any): void {
    const accessToken = response.tokens?.accessToken || response.accessToken;
    const refreshToken = response.tokens?.refreshToken || response.refreshToken;
    const user = response.user;

    if (accessToken) localStorage.setItem('etamid_access_token', accessToken);
    if (refreshToken) localStorage.setItem('etamid_refresh_token', refreshToken);
    if (user) {
      localStorage.setItem('etamid_user', JSON.stringify(user));
      this._currentUser.set(user);
    }
  }

  private clearAuth(): void {
    localStorage.removeItem('etamid_access_token');
    localStorage.removeItem('etamid_refresh_token');
    localStorage.removeItem('etamid_user');
    this._currentUser.set(null);
  }

  private loadStoredUser(): UserProfile | null {
    try {
      const stored = localStorage.getItem('etamid_user');
      return stored ? JSON.parse(stored) : null;
    } catch {
      return null;
    }
  }
}
