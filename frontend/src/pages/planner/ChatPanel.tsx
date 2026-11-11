import { useEffect, useRef, useState } from 'react'
import { ChevronDown, ChevronRight, Lightbulb, LoaderCircle, SendHorizontal, Sparkles, Undo2, X } from 'lucide-react'
import { dayName, STRINGS, type Lang } from './i18n'
import { isArabic, type ChatChange, type Message, type RequestNote } from '../../api/planner'
import { PERIOD_TIMES } from '../../api/timetableExport'

const Ltr = ({ children }: { children: React.ReactNode }) => <bdi dir="ltr">{children}</bdi>

function Changes({ lang, changes }: { lang: Lang; changes: ChatChange[] }) {
  const s = STRINGS[lang]
  const [open, setOpen] = useState(false)
  const shown = open ? changes : []
  return (
    <div className="pl-changes">
      <button type="button" className="pl-linkbtn" aria-expanded={open} onClick={() => setOpen((v) => !v)}>
        {open ? <ChevronDown size={14} /> : <ChevronRight size={14} />} {open ? s.hideChanges : s.showChanges} ({s.changed(changes.length)})
      </button>
      {open && (
        <ul>
          {shown.slice(0, 12).map((c) => (
            <li key={c.key}>
              <Ltr>{c.title}</Ltr>:{' '}
              {c.from ? <>{dayName(lang, c.from.day)} <Ltr>{PERIOD_TIMES[c.from.startPeriod]?.split(' – ')[0]}</Ltr> ← </> : <em>{s.newSession} → </em>}
              {dayName(lang, c.to.day)} <Ltr>{PERIOD_TIMES[c.to.startPeriod]?.split(' – ')[0]}</Ltr>
            </li>
          ))}
          {changes.length > 12 && <li>{s.more(changes.length - 12)}</li>}
        </ul>
      )}
    </div>
  )
}

/**
 * The conversation. The administrator types in Egyptian Arabic or English; the assistant answers in the same language, asks one short question
 * when it must, and lists what it changed. The requests made so far are shown as small notes that can be removed.
 */
export default function ChatPanel({ lang, messages, busy, requests, canUndo, onSend, onChoose, onUndo, onRemoveRequest }: {
  lang: Lang
  messages: Message[]
  busy: boolean
  requests: RequestNote[]
  canUndo: boolean
  onSend: (text: string) => void
  onChoose: (label: string, value: string) => void
  onUndo: () => void
  onRemoveRequest: (id: string) => void
}) {
  const s = STRINGS[lang]
  const [text, setText] = useState('')
  const end = useRef<HTMLDivElement>(null)
  useEffect(() => { end.current?.scrollIntoView({ block: 'end' }) }, [messages.length, busy])
  const lastQuestionId = [...messages].reverse().find((m) => m.question)?.id

  const submit = () => {
    const value = text.trim()
    if (!value || busy) return
    setText('')
    onSend(value)
  }

  return (
    <section className="pl-chat" aria-label={s.chatTitle}>
      <header className="pl-chat-head">
        <h2><Sparkles size={16} aria-hidden="true" /> {s.chatTitle}</h2>
        {canUndo && <button type="button" className="btn btn-sm btn-ghost" onClick={onUndo} disabled={busy}><Undo2 size={14} /> {s.undo}</button>}
      </header>

      <div className="pl-messages" role="log" aria-live="polite">
        {messages.map((m) => (
          <div key={m.id} className={`pl-msg is-${m.role}`}>
            <span className="pl-who">{m.role === 'user' ? s.you : s.agent}</span>
            <div className="pl-bubble" dir={isArabic(m.text) ? 'rtl' : 'ltr'}>
              {m.text.split('\n').map((line, i) => <p key={i}>{line}</p>)}
              {m.notes && m.notes.length > 0 && <ul className="pl-notes">{m.notes.map((n) => <li key={n}>{n}</li>)}</ul>}
              {m.changes && m.changes.length > 0 && <Changes lang={lang} changes={m.changes} />}
              {m.question && m.question.options.length > 0 && m.id === lastQuestionId && (
                <div className="pl-options">
                  {m.question.options.map((o) => <button key={o.value} type="button" className="pl-chip" disabled={busy} onClick={() => onChoose(o.label, o.value)}>{o.label}</button>)}
                </div>
              )}
            </div>
          </div>
        ))}
        {busy && <div className="pl-msg is-agent"><span className="pl-who">{s.agent}</span><div className="pl-bubble pl-typing"><LoaderCircle size={15} className="spin" /> {s.thinking}</div></div>}
        <div ref={end} />
      </div>

      {requests.length > 0 && (
        <div className="pl-requests" aria-label={s.yourRequests}>
          <strong>{s.yourRequests}</strong>
          <ul>
            {requests.map((r) => (
              <li key={r.id}><span>{r.text}</span><button type="button" aria-label={`${s.removeRequest}: ${r.text}`} title={s.removeRequest} onClick={() => onRemoveRequest(r.id)} disabled={busy}><X size={12} /></button></li>
            ))}
          </ul>
        </div>
      )}

      {messages.filter((m) => m.role === 'user').length === 0 && (
        <div className="pl-examples">
          <span><Lightbulb size={13} aria-hidden="true" /> {s.tryAsking}</span>
          {s.examples.map((e) => <button key={e} type="button" className="pl-chip" disabled={busy} onClick={() => onSend(e)}>{e}</button>)}
        </div>
      )}

      <form className="pl-composer" onSubmit={(e) => { e.preventDefault(); submit() }}>
        <textarea
          className="input" rows={2} dir="auto" value={text} placeholder={s.placeholder} aria-label={s.placeholder} disabled={busy}
          onChange={(e) => setText(e.target.value)}
          onKeyDown={(e) => { if (e.key === 'Enter' && !e.shiftKey) { e.preventDefault(); submit() } }}
        />
        <button type="submit" className="btn btn-primary" disabled={busy || text.trim().length === 0} aria-label={s.send}><SendHorizontal size={16} className="pl-send-icon" /><span>{s.send}</span></button>
      </form>
    </section>
  )
}
