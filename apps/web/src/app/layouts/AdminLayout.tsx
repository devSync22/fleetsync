import {
  History,
  LayoutGrid,
  Mail,
  Send,
  SlidersHorizontal,
  SquareCheckBig,
  Truck,
  User,
  UserPlus,
  Users,
} from 'lucide-react'
import { Outlet } from 'react-router'
import { AppSidebar, type SidebarNavItem } from '@/components/shared/AppSidebar'
import { TopBar } from '@/components/shared/TopBar'
import { NotificationsBell } from '@/features/notifications/components/NotificationsBell'
import { useShellUser } from './useShellUser'

/**
 * Fleet Administrator sidebar, in the order of the "Admin — Dashboard" frame (37:478).
 * "Email delivery" (the outgoing email log from the Email module, KAN-356) sits after
 * internal Mail so the two mail-related pages stay together.
 */
const navItems: SidebarNavItem[] = [
  { label: 'Dashboard', to: '/admin', icon: LayoutGrid, end: true },
  { label: 'User accounts', to: '/admin/users', icon: Users },
  { label: 'Applications', to: '/admin/applications', icon: UserPlus },
  { label: 'Vehicles', to: '/admin/vehicles', icon: Truck },
  { label: 'Reference data', to: '/admin/reference-data', icon: SlidersHorizontal },
  { label: 'Change approvals', to: '/admin/change-approvals', icon: SquareCheckBig },
  { label: 'Mail', to: '/admin/mail', icon: Mail },
  { label: 'Email delivery', to: '/admin/emails', icon: Send },
  { label: 'Audit log', to: '/admin/audit-log', icon: History },
]

const footerItems: SidebarNavItem[] = [{ label: 'Profile', to: '/admin/profile', icon: User }]

/**
 * Shell for every /admin/* page: Administrator sidebar, top bar with the admin's notifications.
 * The name, initials, role label and "Log out" come from the signed-in user (useShellUser),
 * like the coordinator and customer layouts, instead of a hard-coded placeholder.
 */
export function AdminLayout() {
  const currentUser = useShellUser()

  return (
    <div className="flex min-h-screen bg-background">
      <AppSidebar
        roleLabel="Administrator"
        items={navItems}
        footerItems={footerItems}
        onLogout={currentUser.logOut}
      />
      <div className="flex min-w-0 flex-1 flex-col">
        <TopBar
          userName={currentUser.name}
          userRole={currentUser.roleLabel}
          initials={currentUser.initials}
          searchPlaceholder="Search users, vehicles, audit records…"
          notifications={<NotificationsBell role="admin" />}
        />
        <main className="flex-1 px-8 pt-7 pb-10">
          <Outlet />
        </main>
      </div>
    </div>
  )
}
