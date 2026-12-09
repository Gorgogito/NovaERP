export interface TokenResponse { accessToken: string; accessTokenExpiresAt: string; refreshToken: string }
export interface Me { userId: string; tenant: string; username: string; displayName: string; permissions: string[] }
export interface UserDto { id: string; username: string; displayName: string; email: string | null; isActive: boolean; roles: string[] }
export interface RoleDto { id: string; code: string; name: string; isSystem: boolean; permissions: string[] }
export interface AuditEntry { id: number; at: string; userId: string | null; username: string | null; action: string; entity: string | null; entityId: string | null; detailJson: string | null; ip: string | null }
export interface CurrencyDto { code: string; name: string; symbol: string; decimals: number; isLocal: boolean; isActive: boolean }
export interface ExchangeRateDto { currencyCode: string; rateDate: string; buy: number; sell: number; source: string }

export const Permissions = {
  UsersRead: 'platform.users.read', UsersManage: 'platform.users.manage',
  RolesRead: 'platform.roles.read', RolesManage: 'platform.roles.manage',
  AuditRead: 'platform.audit.read', SettingsRead: 'platform.settings.read', SettingsManage: 'platform.settings.manage',
} as const
export interface NumberSeriesDto { id: string; documentType: string; code: string; nextNumber: number; padding: number; isActive: boolean }
export interface ParameterDto { key: string; validFrom: string; value: string; source: string }
export interface UdfDefinitionDto { id: string; entity: string; key: string; label: string; dataType: string; required: boolean; options: string[] | null; isSearchable: boolean; isActive: boolean; sortOrder: number }
