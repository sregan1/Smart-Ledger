import { useSyncExternalStore } from 'react'

/** Small choices remembered in this browser, such as the theme and whether tips show. */
const listeners = new Set<() => void>()
const read = (key: string) => localStorage.getItem(`smartledger.${key}`)

export function usePreference(key: string, fallback: string): [string, (value: string) => void] {
  const value = useSyncExternalStore(
    (listener) => { listeners.add(listener); return () => listeners.delete(listener) },
    () => read(key) ?? fallback,
  )
  return [value, (next) => { localStorage.setItem(`smartledger.${key}`, next); listeners.forEach((l) => l()) }]
}

export const initialTheme = () => read('theme') ?? (window.matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light')
