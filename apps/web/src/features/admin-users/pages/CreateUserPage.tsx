import { useState, type FormEvent, type ReactNode } from 'react'
import { Link, useNavigate, useSearchParams } from 'react-router'
import { Banner } from '@/components/shared/Banner'
import { Breadcrumbs } from '@/components/shared/Breadcrumbs'
import { OptionCard } from '@/components/shared/OptionCard'
import { PageHeader } from '@/components/shared/PageHeader'
import { SelectField } from '@/components/shared/SelectField'
import { TextField } from '@/components/shared/TextField'
import { Button } from '@/components/ui/button'
import { useAction } from '@/hooks/useAction'
import { licenceClasses, licenceClassLabels, type LicenceClass } from '@/lib/licenceClasses'
import { formatDate } from '@/lib/utils'
import { createRoleDescriptions, roleInfo } from '../roles'
import { createUser } from '../services/adminUsersApi'
import type { CreatableRole } from '../types'

// Fleet Administrators aren't created here: an operator sets them up (DI-02), so the API refuses that role.
const creatableRoles: CreatableRole[] = ['driver', 'mechanic', 'coordinator', 'owner']
const isCreatableRole = (value: string | null): value is CreatableRole => creatableRoles.includes(value as CreatableRole)

type Form = {
  fullName: string
  nic: string
  email: string
  mobile: string
  role: CreatableRole
  licenceNumber: string
  licenceClass: LicenceClass
  licenceExpiry: string
}

type Errors = Partial<Record<keyof Form, string>>

/** Client-side checks; the API validates again. Sri Lankan NIC: 9 digits + V/X, or 12 digits. */
function validate(form: Form): Errors {
  const errors: Errors = {}
  if (!form.fullName.trim()) errors.fullName = 'Enter the full name'
  if (!/^(\d{9}[VvXx]|\d{12})$/.test(form.nic.trim())) errors.nic = 'Enter a valid NIC (e.g. 199208765432)'
  if (!/^\S+@\S+\.\S+$/.test(form.email.trim())) errors.email = 'Enter a valid email address'
  if (form.mobile.replace(/\D/g, '').length !== 10) errors.mobile = 'Enter a 10-digit mobile number'
  if (form.role === 'driver') {
    if (!form.licenceNumber.trim()) errors.licenceNumber = 'Enter the licence number'
    if (!form.licenceExpiry) errors.licenceExpiry = 'Pick the expiry date'
    else if (new Date(form.licenceExpiry) <= new Date()) errors.licenceExpiry = 'This licence has already expired'
  }
  return errors
}

function FormSection({ title, subtitle, children }: { title: string; subtitle?: string; children: ReactNode }) {
  return (
    <section className="rounded-xl border bg-card">
      <header className="flex flex-col gap-0.5 border-b px-6 py-4">
        <h2 className="text-base leading-6 font-semibold">{title}</h2>
        {subtitle && <p className="text-xs text-muted-foreground">{subtitle}</p>}
      </header>
      <div className="px-6 py-5">{children}</div>
    </section>
  )
}

/**
 * "Admin — User accounts / Create user" (109:2970). Administrators add staff directly; customer companies register
 * themselves. `?role=driver` pre-selects a role (used by "Add driver").
 *
 * The person is emailed a setup link and chooses their own password, so the frame's "temporary password" option is
 * left out (the administrator never sets or sees a password). The frame's Employee ID, Depot and licence copy aren't
 * stored by the API and are left out too; the administrator checks the person's papers before creating the account.
 */
export function CreateUserPage() {
  const navigate = useNavigate()
  const [searchParams] = useSearchParams()
  const presetRole = searchParams.get('role')
  const { run, pending, error } = useAction(createUser)
  const [submitted, setSubmitted] = useState(false)
  const [form, setForm] = useState<Form>({
    fullName: '',
    nic: '',
    email: '',
    mobile: '',
    role: isCreatableRole(presetRole) ? presetRole : 'driver',
    licenceNumber: '',
    licenceClass: 'heavy',
    licenceExpiry: '',
  })

  const errors = submitted ? validate(form) : {}
  const firstName = form.fullName.trim().split(' ')[0] || 'They'

  function set<K extends keyof Form>(key: K, value: Form[K]) {
    setForm((current) => ({ ...current, [key]: value }))
  }

  async function submit(event: FormEvent) {
    event.preventDefault()
    setSubmitted(true)
    if (Object.keys(validate(form)).length > 0) return
    const result = await run({
      fullName: form.fullName,
      nic: form.nic,
      email: form.email,
      mobile: form.mobile,
      role: form.role,
      driver: form.role === 'driver' ? { licenceNumber: form.licenceNumber, licenceClass: form.licenceClass, licenceExpiry: form.licenceExpiry } : null,
    })
    // The account appears in the list once the person opens the link, so the list says so instead of opening it.
    if (result) {
      navigate('/admin/users', {
        state: {
          notice: `A setup link was emailed to ${result.email} (valid until ${formatDate(result.activationLinkExpiresAt)}). The account appears here once they choose a password; until then it is listed under Applications as ${result.reference}.`,
        },
      })
    }
  }

  return (
    <form onSubmit={submit} noValidate className="flex flex-col gap-6">
      <div className="flex flex-col gap-4">
        <Breadcrumbs items={[{ label: 'User accounts', to: '/admin/users' }, { label: 'Create user' }]} />
        <PageHeader
          title="Create user"
          description="Add a staff member directly. Customer companies register themselves or apply through Applications."
        />
      </div>


      <div className="grid items-start gap-6 xl:grid-cols-[minmax(0,1fr)_340px]">
        <div className="flex min-w-0 flex-col gap-6">
          <FormSection title="Personal details">
            <div className="grid gap-x-4 gap-y-4 md:grid-cols-2">
              <TextField
                label="Full name"
                value={form.fullName}
                onChange={(e) => set('fullName', e.target.value)}
                placeholder="Pradeep Kumara"
                invalid={!!errors.fullName}
                helperText={errors.fullName}
                autoComplete="off"
              />
              <TextField
                label="NIC number"
                monospace
                value={form.nic}
                onChange={(e) => set('nic', e.target.value)}
                placeholder="199208765432"
                invalid={!!errors.nic}
                helperText={errors.nic}
              />
              <TextField
                label="Work email"
                type="email"
                value={form.email}
                onChange={(e) => set('email', e.target.value)}
                placeholder="pradeep.k@fms.lk"
                invalid={!!errors.email}
                helperText={errors.email ?? 'Used to sign in'}
              />
              <TextField
                label="Mobile"
                type="tel"
                monospace
                value={form.mobile}
                onChange={(e) => set('mobile', e.target.value)}
                placeholder="077 900 3344"
                invalid={!!errors.mobile}
                helperText={errors.mobile}
              />
            </div>
          </FormSection>

          <FormSection title="Role" subtitle="Decides what this person can see and do">
            <fieldset className="grid gap-3 md:grid-cols-2">
              <legend className="sr-only">Role</legend>
              {creatableRoles.map((role) => (
                <OptionCard
                  key={role}
                  name="role"
                  value={role}
                  checked={form.role === role}
                  onSelect={(value) => set('role', value as CreatableRole)}
                  title={roleInfo[role].label}
                  description={createRoleDescriptions[role]}
                />
              ))}
            </fieldset>
          </FormSection>

          {form.role === 'driver' && (
            <FormSection title="Driver details" subtitle="Shown because the role is Driver">
              <div className="grid gap-x-4 gap-y-4 md:grid-cols-2">
                <TextField
                  label="Licence number"
                  monospace
                  value={form.licenceNumber}
                  onChange={(e) => set('licenceNumber', e.target.value)}
                  placeholder="B1122334"
                  invalid={!!errors.licenceNumber}
                  helperText={errors.licenceNumber}
                />
                <SelectField
                  label="Licence class"
                  options={licenceClasses.map((c) => ({ value: c, label: licenceClassLabels[c] }))}
                  value={form.licenceClass}
                  onChange={(e) => set('licenceClass', e.target.value as LicenceClass)}
                />
                <TextField
                  label="Licence expiry"
                  type="date"
                  value={form.licenceExpiry}
                  onChange={(e) => set('licenceExpiry', e.target.value)}
                  invalid={!!errors.licenceExpiry}
                  helperText={errors.licenceExpiry}
                />
              </div>
            </FormSection>
          )}

          {error && <Banner tone="danger" title="Couldn’t create the user" message={error.message} />}

          <div className="flex gap-2">
            <Button asChild variant="outline">
              <Link to="/admin/users">Cancel</Link>
            </Button>
            <Button type="submit" disabled={pending}>
              {pending ? 'Creating…' : 'Create user'}
            </Button>
          </div>
        </div>

        <div className="flex min-w-0 flex-col gap-6">
          <FormSection title="Sign-in setup">
            <OptionCard
              name="sign-in"
              value="setup-link"
              checked
              onSelect={() => undefined}
              title="Email a setup link"
              description="They choose their own password; nobody else ever sees it"
            />
          </FormSection>

          <FormSection title="What happens next">
            <ol className="flex flex-col gap-3 text-[13px] leading-5">
              {[
                `${firstName} gets an email with a link to set a password.`,
                `When they do, the account is created as Active with the ${roleInfo[form.role].label} role.`,
                'The creation is recorded in the audit log.',
              ].map((step, i) => (
                <li key={step} className="flex gap-3">
                  <span className="flex size-5 shrink-0 items-center justify-center rounded-full bg-secondary text-[11px] font-semibold text-muted-foreground">
                    {i + 1}
                  </span>
                  {step}
                </li>
              ))}
            </ol>
          </FormSection>
        </div>
      </div>
    </form>
  )
}
