import { Mail } from 'lucide-react'
import { Outlet } from 'react-router'
import { AppSidebar, type SidebarNavItem } from '@/components/shared/AppSidebar'
import { TopBar } from '@/components/shared/TopBar'
import { useShellUser } from './useShellUser'

const navItems: SidebarNavItem[] = [
  { label: 'Email delivery', to: '/admin/emails', icon: Mail },
]

export function AdminLayout() {
  const currentUser = useShellUser()

  return (
    <div className="flex min-h-screen bg-background">
      <AppSidebar
        roleLabel="Fleet administrator"
        items={navItems}
        footerItems={[]}
        onLogout={currentUser.logOut}
      />
      <div className="flex min-w-0 flex-1 flex-col">
        <TopBar
          userName={currentUser.name}
          userRole={currentUser.roleLabel}
          initials={currentUser.initials}
          searchPlaceholder="Search email logs…"
        />
        <main className="flex-1 px-8 pt-7 pb-10">
          <Outlet />
        </main>
      </div>
    </div>
  )
}
