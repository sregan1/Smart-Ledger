import type { ReactNode } from 'react'
import { linkButton } from './styles'
import { Dialog } from './ui'

/** Shows a PDF in the page, exactly as the customer will get it. */
export function PdfDialog({ title, url, download, note, children, onClose }: { title: string; url: string; download?: string; note?: string; children?: ReactNode; onClose: () => void }) {
  return (
    <Dialog title={title} wide onClose={onClose}>
      <div className="space-y-4">
        <iframe title={title} src={`${url}#view=FitH`} className="h-[65vh] w-full rounded border border-slate-300 bg-slate-100 dark:border-slate-700" />
        <div className="flex flex-wrap items-center justify-end gap-2">
          {note && <p className="mr-auto text-sm text-slate-600 dark:text-slate-400">{note}</p>}
          <a href={url} target="_blank" rel="noreferrer" className={linkButton}>Open in a new tab</a>
          {download && <a href={download} download className={linkButton}>Download PDF</a>}
          {children}
        </div>
      </div>
    </Dialog>
  )
}
