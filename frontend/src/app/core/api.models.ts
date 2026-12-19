export type Role = 'Admin' | 'Accountant' | 'Tenant';
export type UnitStatus = 'Available' | 'Occupied' | 'Maintenance';
export type ContractStatus = 'Active' | 'ExpiringSoon' | 'Expired' | 'Terminated';
export type ChargeStatus = 'Pending' | 'UnderReview' | 'Paid' | 'Rejected' | 'Overdue';
export type InvoiceStatus = 'Unbilled' | 'Requested' | 'Stamped' | 'Cancelled';
export type LateFeeType = 'Fixed' | 'Percentage';

export interface LoginRequest { organizationId: string; email: string; password: string }
export interface RefreshRequest { organizationId: string; refreshToken: string }
export interface LogoutRequest { refreshToken: string }
export interface TokenResponse { accessToken: string; expiresIn: number; refreshToken: string; refreshExpiresAt: string }
export interface SessionView { userId: string; organizationId: string; fullName: string; organizationName: string; role: Role }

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
export interface ChangeTermsRequest { terms: LeaseTermsRequest }
export interface ContractView extends Omit<ContractRequest, 'terms'> {
  id: string; terminatedOn: string | null; status: ContractStatus; rowVersion: string;
  propertyId: string; propertyName: string; unitCode: string; leaseTenantName: string;
  terms: LeaseTermsRequest & { isValid: boolean };
}
export interface ChargeView {
  id: string; contractId: string; billingPeriod: string; dueDate: string; baseRentAmount: number; maintenanceAmount: number;
  lateFeeAmount: number; totalAmount: number; status: ChargeStatus; receiptUploadedAt: string | null;
  paidAt: string | null; reviewedByUserId: string | null; rejectionReason: string | null; rowVersion: string;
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
}
export interface ProblemDetails {
  title?: string; detail?: string; status?: number; code?: string; correlationId?: string;
  errors?: Record<string, string[]>;
}

