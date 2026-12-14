import { createLink, type LinkComponent } from '@tanstack/react-router'
import type { ComponentProps, ReactNode } from 'react'
import { cn } from '@/lib/cn'

/** Breadcrumb. The landmark label is what tells a screen reader which nav this is. */
export function Breadcrumb({
  children,
  className,
}: {
  children: ReactNode
  className?: string
}) {
  return (
    <nav aria-label="Breadcrumb" className={className}>
      <ol className="flex flex-wrap items-center gap-1.5 text-sm">{children}</ol>
    </nav>
  )
}

const crumbLinkClass =
  'rounded-control text-content-muted underline-offset-2 hover:text-content hover:underline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-focus-ring'

function Separator() {
  return (
    <span aria-hidden="true" className="text-content-muted">
      /
    </span>
  )
}

interface BreadcrumbItemProps {
  /** The last crumb. Rendered as text with `aria-current`, never as a link. */
  current?: boolean
  href?: string
  children: ReactNode
}

export function BreadcrumbItem({ current, href, children }: BreadcrumbItemProps) {
  return (
    <li className="flex items-center gap-1.5">
      {current || !href ? (
        <span
          aria-current={current ? 'page' : undefined}
          className={cn(current ? 'font-medium text-content' : 'text-content-muted')}
        >
          {children}
        </span>
      ) : (
        <a href={href} className={crumbLinkClass}>
          {children}
        </a>
      )}
      {!current && <Separator />}
    </li>
  )
}

function CrumbAnchor({ className, ...props }: ComponentProps<'a'>) {
  return <a className={cn(crumbLinkClass, className)} {...props} />
}

const CrumbLink = createLink(CrumbAnchor)

/**
 * A crumb that is a router link (`to`, `params`, `search`, typed against the routes), for a route inside this app: it
 * navigates in the client, keeping the query cache, where `BreadcrumbItem`'s `href` reloads the page. Never the
 * current crumb.
 */
export const BreadcrumbLinkItem: LinkComponent<typeof CrumbAnchor> = (props) => (
  <li className="flex items-center gap-1.5">
    <CrumbLink {...props} />
    <Separator />
  </li>
)
