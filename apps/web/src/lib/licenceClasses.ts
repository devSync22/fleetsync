/*
 * Sri Lankan driving licence groups, named as the Auth API sends them ("light", "light-lorry", "heavy",
 * "heavy-trailer"). Shared by the Applications and User accounts features.
 */

export type LicenceClass = 'light' | 'light-lorry' | 'heavy' | 'heavy-trailer'

export const licenceClassLabels: Record<LicenceClass, string> = {
  light: 'Light vehicle',
  'light-lorry': 'Light lorry',
  heavy: 'Heavy vehicle',
  'heavy-trailer': 'Heavy vehicle with trailer',
}

/** The classes in the order the forms list them. */
export const licenceClasses = Object.keys(licenceClassLabels) as LicenceClass[]

export const isLicenceClass = (value: string): value is LicenceClass => value in licenceClassLabels
