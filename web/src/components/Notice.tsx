import type { ReactNode } from 'react'

/** A calm panel for a decision from our team: a heading, one sentence, then labelled details. */
export default function Notice({ title, tone = 'info', children, rows }: {
  title: string
  tone?: 'info' | 'warn'
  children: ReactNode
  rows: [string, ReactNode][]
}) {
  return (
    <section className={`notice notice-${tone}`} role="status">
      <h2>{title}</h2>
      <p>{children}</p>
      <dl>{rows.map(([label, value]) => <div key={label}><dt>{label}</dt><dd>{value}</dd></div>)}</dl>
    </section>
  )
}
