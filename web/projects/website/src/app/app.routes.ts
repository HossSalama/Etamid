import { Routes } from '@angular/router';
import { authGuard } from './core/guards/auth.guard';

export const routes: Routes = [
  {
    path: '',
    pathMatch: 'full',
    redirectTo: 'home',
  },
  {
    path: 'auth/welcome',
    loadComponent: () =>
      import('./features/auth/welcome/welcome.component').then(
        (m) => m.WelcomeComponent
      ),
  },
  {
    path: 'auth/login',
    loadComponent: () =>
      import('./features/auth/login/login.component').then(
        (m) => m.LoginComponent
      ),
  },
  {
    path: 'auth/forgot-password',
    loadComponent: () =>
      import('./features/auth/forgot-password/forgot-password.component').then(
        (m) => m.ForgotPasswordComponent
      ),
  },
  {
    path: 'auth/register-individual',
    loadComponent: () =>
      import('./features/auth/register-individual/register-individual.component').then(
        (m) => m.RegisterIndividualComponent
      ),
  },
  {
    path: 'auth/register-company',
    loadComponent: () =>
      import('./features/auth/register-company/register-company.component').then(
        (m) => m.RegisterCompanyComponent
      ),
  },
  {
    path: 'auth/verify-otp',
    loadComponent: () =>
      import('./features/auth/verify-otp/verify-otp.component').then(
        (m) => m.VerifyOtpComponent
      ),
  },
  {
    path: 'home',
    loadComponent: () =>
      import('./features/dashboard/home.component').then(
        (m) => m.HomeComponent
      ),
  },
  {
    path: 'about',
    loadComponent: () =>
      import('./features/marketing/about/about.component').then(
        (m) => m.AboutComponent
      ),
  },
  {
    path: 'pricing',
    loadComponent: () =>
      import('./features/marketing/pricing/pricing.component').then(
        (m) => m.PricingComponent
      ),
  },
  {
    path: 'faq',
    loadComponent: () =>
      import('./features/marketing/faq/faq.component').then(
        (m) => m.FaqComponent
      ),
  },
  {
    path: 'contact',
    loadComponent: () =>
      import('./features/marketing/contact/contact.component').then(
        (m) => m.ContactComponent
      ),
  },
  {
    // Registered-user Contact Us (design screen): creates a support ticket.
    // The guest form above stays at /contact (guest message, no ticket).
    path: 'support/contact',
    canActivate: [authGuard],
    loadComponent: () =>
      import('./features/support/contact-us.component').then(
        (m) => m.ContactUsComponent
      ),
  },
  {
    // Support Requests (design screen): the user's tickets + disputes.
    // No new backend: GET /api/v1/support/tickets + GET /api/v1/me/disputes.
    path: 'support/requests',
    canActivate: [authGuard],
    loadComponent: () =>
      import('./features/support/support-requests.component').then(
        (m) => m.SupportRequestsComponent
      ),
  },
  {
    path: 'features',
    loadComponent: () =>
      import('./features/marketing/features/features.component').then(
        (m) => m.FeaturesPageComponent
      ),
  },
  {
    path: 'how-it-works',
    loadComponent: () =>
      import('./features/marketing/how-it-works/how-it-works.component').then(
        (m) => m.HowItWorksPageComponent
      ),
  },
  {
    path: 'terms',
    loadComponent: () =>
      import('./features/marketing/terms/terms.component').then(
        (m) => m.TermsComponent
      ),
  },
  {
    path: 'privacy',
    loadComponent: () =>
      import('./features/marketing/privacy/privacy.component').then(
        (m) => m.PrivacyComponent
      ),
  },
  {
    path: 'deals/new',
    loadComponent: () =>
      import('./features/deals/new-deal.component').then(
        (m) => m.NewDealComponent
      ),
  },
  {
    path: 'wallet',
    loadComponent: () =>
      import('./features/wallet/wallet.component').then(
        (m) => m.WalletComponent
      ),
  },
  {
    path: 'deals/:id/accept',
    loadComponent: () =>
      import('./features/deals/accept-deal.component').then(
        (m) => m.AcceptDealComponent
      ),
  },
  {
    // Deal failure screen (deal failure.png): buyer did not receive the
    // product — read-only deal card + link to Contact Us.
    path: 'deals/:id/not-received',
    canActivate: [authGuard],
    loadComponent: () =>
      import('./features/deals/deal-not-received.component').then(
        (m) => m.DealNotReceivedComponent
      ),
  },
  {
    path: 'deals/:id',
    loadComponent: () =>
      import('./features/deals/deal-detail.component').then(
        (m) => m.DealDetailComponent
      ),
  },
  {
    path: 'deals/:id/dispute',
    loadComponent: () =>
      import('./features/disputes/dispute-page.component').then(
        (m) => m.DisputePageComponent
      ),
  },
  {
    path: 'deals/:id/dispute/open',
    loadComponent: () =>
      import('./features/disputes/open-dispute-page.component').then(
        (m) => m.OpenDisputePageComponent,
      ),
  },
  {
    path: 'notifications',
    loadComponent: () =>
      import('./features/notifications/notifications-page.component').then(
        (m) => m.NotificationsPageComponent,
      ),
  },
  {
    // حسابي — the design's profile page (bank account moved here from
    // the home sidebar; عناويني and بيانات المتجر removed).
    path: 'profile',
    canActivate: [authGuard],
    loadComponent: () =>
      import('./features/profile/profile-page.component').then(
        (m) => m.ProfilePageComponent
      ),
  },
  {
    path: 'profile/edit',
    canActivate: [authGuard],
    loadComponent: () =>
      import('./features/profile/edit-profile.component').then(
        (m) => m.EditProfileComponent
      ),
  },
  {
    path: 'profile/bank-account',
    canActivate: [authGuard],
    loadComponent: () =>
      import('./features/profile/edit-bank-account.component').then(
        (m) => m.EditBankAccountComponent
      ),
  },
  {
    path: 'addresses',
    loadComponent: () =>
      import('./features/profile/my-addresses.component').then(
        (m) => m.MyAddressesComponent
      ),
  },
  {
    path: 'store/:sellerId',
    loadComponent: () =>
      import('./features/store/store-page.component').then(
        (m) => m.StorePageComponent
      ),
  },
  {
    path: 'company-deals',
    loadComponent: () =>
      import('./features/company/company-deals.component').then(
        (m) => m.CompanyDealsComponent
      ),
  },
  {
    path: 'company-deals/new',
    loadComponent: () =>
      import('./features/company/company-deal-wizard.component').then(
        (m) => m.CompanyDealWizardComponent
      ),
  },
  {
    path: 'company-deals/success/:id',
    loadComponent: () =>
      import('./features/company/company-deal-success.component').then(
        (m) => m.CompanyDealSuccessComponent
      ),
  },
  {
    path: 'company-deals/:id/installments/:installmentId/approve',
    loadComponent: () =>
      import('./features/company/company-installment-approval.component').then(
        (m) => m.CompanyInstallmentApprovalComponent
      ),
  },
  {
    path: 'company-deals/:id',
    loadComponent: () =>
      import('./features/company/company-deal-detail.component').then(
        (m) => m.CompanyDealDetailComponent
      ),
  },
  {
    path: 'company-deals/:id/edit',
    loadComponent: () =>
      import('./features/company/company-deal-wizard.component').then(
        (m) => m.CompanyDealWizardComponent
      ),
  },
  {
    path: '**',
    redirectTo: 'home',
  },
];
