export type Role = 'Admin' | 'Accountant' | 'Tenant';
export type UnitStatus = 'Available' | 'Occupied' | 'Maintenance';
export type ContractStatus = 'Active' | 'ExpiringSoon' | 'Expired' | 'Terminated';
export type ChargeStatus = 'Pending' | 'UnderReview' | 'Paid' | 'Rejected' | 'Overdue' | 'PartiallyPaid';
export type PaymentMethod = 'Transfer' | 'Cash' | 'Card' | 'Check';
export type ChargeKind = 'MonthlyRent' | 'Extraordinary';
export type ExpenseCategory = 'Mantenimiento' | 'Servicios' | 'Vigilancia' | 'Limpieza' | 'Impuestos' | 'Otro';
export type InvoiceStatus = 'Unbilled' | 'Requested' | 'Stamped' | 'Cancelled';
export type LateFeeType = 'Fixed' | 'Percentage';

export interface LoginRequest { organizationId: string; email: string; password: string }
export interface RefreshRequest { organizationId: string; refreshToken: string }
export interface LogoutRequest { refreshToken: string }
export interface TokenResponse { accessToken: string; expiresIn: number; refreshToken: string; refreshExpiresAt: string }
export interface SessionView {
  userId: string; organizationId: string; fullName: string; organizationName: string; role: Role;
  hasAvatar: boolean; trackExpenses: boolean; contactWhatsApp: string | null;
}
export interface ProfileView { userId: string; fullName: string; email: string; role: Role; hasAvatar: boolean }
export interface OrganizationSettings { name: string; taxId: string; trackExpenses: boolean; contactWhatsApp: string | null }
export interface OrganizationSettingsView extends OrganizationSettings { id: string }
export interface ChangePasswordRequest { currentPassword: string; newPassword: string }
export interface ExpenseRequest {
  propertyId: string | null; category: ExpenseCategory; description: string; amount: number;
  expenseDate: string; reference: string | null;
}
export interface ExpenseView extends ExpenseRequest {
  id: string; propertyName: string | null; recordedByUserId: string; createdAt: string;
}
export interface ExpenseFilters { from?: string; to?: string; propertyId?: string; category?: ExpenseCategory }
export interface AssistantReply {
  mode: 'Local' | 'Connected'; title: string; message: string;
  metrics: { label: string; value: number; unit: 'MXN' | 'Count' }[];
  rows: { label: string; detail: string; amount: number | null; date: string | null }[];
  draft: string | null; actionPath: string | null;
}

export interface PropertyRequest { name: string; address: string; city: string; totalFloors: number; isActive: boolean }
export interface PropertyView extends PropertyRequest { id: string }
export interface UnitRequest {
  code: string; floor: number; areaSqm: number; baseMonthlyRent: number; defaultMaintenanceFee: number; maintenance: boolean;
}
export interface UnitView extends Omit<UnitRequest, 'maintenance'> { id: string; propertyId: string; status: UnitStatus }
export interface UserView { id: string; email: string; fullName: string; role: Role; isActive: boolean }
export interface UserRequest { email: string; password: string; fullName: string; role: Role }
export interface LeaseTenantRequest {
  userId: string | null; businessName: string; rfc: string; taxRegime: string; cfdiUse: string;
  contactName: string; email: string; whatsAppPhone: string;
}
export interface LeaseTenantView extends LeaseTenantRequest { id: string }

export interface LeaseTermsRequest {
  monthlyRent: number; maintenanceFee: number; paymentDueDay: number; lateFeeType: LateFeeType;
  lateFeeValue: number; securityDeposit: number;
}
export interface ContractRequest {
  unitId: string; leaseTenantId: string; startDate: string; endDate: string; terms: LeaseTermsRequest;
}
export interface RenewContractRequest {
  startDate: string; endDate: string; increasePercentage?: number; terms?: LeaseTermsRequest;
}
export interface ContractView extends Omit<ContractRequest, 'terms'> {
  id: string; terminatedOn: string | null; status: ContractStatus; rowVersion: string;
  propertyId: string; propertyName: string; unitCode: string; leaseTenantName: string; renewedFromId: string | null;
  terms: LeaseTermsRequest & { isValid: boolean };
}
export interface ChargeView {
  id: string; contractId: string; billingPeriod: string; dueDate: string; baseRentAmount: number; maintenanceAmount: number;
  lateFeeAmount: number; totalAmount: number; status: ChargeStatus; receiptUploadedAt: string | null;
  paidAt: string | null; reviewedByUserId: string | null; rejectionReason: string | null; rowVersion: string;
  paidAmount: number; balanceRemaining: number; lastPaymentAt: string | null;
  kind: ChargeKind; concept: string; description: string | null;
}
export interface ExtraordinaryChargeRequest {
  contractId: string; billingPeriod: string; dueDate: string; concept: string; description: string | null; amount: number;
}
export interface RecordPaymentRequest { amount: number; method: PaymentMethod; reference?: string; notes?: string; paidOn?: string }
export interface ApprovePaymentRequest { amount?: number; method?: PaymentMethod; reference?: string }
export interface ChargePaymentView {
  id: string; rentChargeId: string; amount: number; method: PaymentMethod; reference: string | null;
  notes: string | null; paidAt: string; recordedByUserId: string;
}
export type ChargeDateField = 'dueDate' | 'paidAt' | 'billingPeriod';
export type ChargeReportFormat = 'csv' | 'xlsx' | 'pdf';
export interface ChargeFilters {
  from?: string; to?: string; dateField?: ChargeDateField; propertyId?: string; status?: ChargeStatus;
}
export interface ChargeReportSummary {
  totalCharges: number; expectedTotal: number; collectedTotal: number; pendingBalance: number; overdueBalance: number;
}
export interface ChargeReportRow {
  chargeId: string; propertyName: string; unitCode: string; leaseTenantName: string; rfc: string; billingPeriod: string;
  dueDate: string; baseRentAmount: number; maintenanceAmount: number; lateFeeAmount: number;
  totalAmount: number; paidAmount: number; balanceRemaining: number; status: ChargeStatus; lastPaymentAt: string | null;
  kind: ChargeKind; concept: string; description: string | null;
}
export interface ChargeReportView {
  summary: ChargeReportSummary; rows: ChargeReportRow[]; expensesTotal: number | null; netIncome: number | null;
}
export interface InvoiceView {
  id: string; rentChargeId: string; fiscalUuid: string | null; series: string | null; folio: string | null;
  status: InvoiceStatus; stampedAt: string | null;
}
export interface AuditView {
  id: string; userId: string | null; entityName: string; entityId: string; action: string;
  oldValuesJson: string | null; newValuesJson: string; createdAt: string;
}
export interface BillingCycleView { billingPeriod: string; chargesCreated: number; chargesOverdue: number }
export interface CollectionMonth { month: string; collectedAmount: number; pendingAmount: number; overdueAmount: number }
export interface DashboardView {
  month: string; expectedMonthlyIncome: number; collectedAmount: number; overdueBalance: number; occupancyRate: number;
  expiringContractsCount: number; expiringContractsIn60Days: number; collectionSeries: CollectionMonth[];
  expensesTotal: number | null; netIncome: number | null;
}
export interface ProblemDetails {
  title?: string; detail?: string; status?: number; code?: string; correlationId?: string;
  errors?: Record<string, string[]>;
}

