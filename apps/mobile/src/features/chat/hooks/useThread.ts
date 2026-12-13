import { useEffect, useState } from 'react';

import { ApiError } from '@/services/apiClient';

import { useChat } from '../ChatProvider';
import { chatService } from '../services/chatService';
import type { Message } from '../types';
import { validateMessage } from '../validation';

export type ThreadState =
  | { kind: 'loading' }
  | { kind: 'error'; message: string }
  | { kind: 'loaded'; threadId: string; messages: Message[] };

/** Refusals a retry can't fix: the person left the order, the room closed, or no coordinator yet. */
const REFUSED = ['chat.participant_not_allowed', 'chat.room_closed', 'chat.no_coordinator'];

/** The optimistic copy, the POST answer and the hub echo of one message share its clientMessageId. */
const keyOf = (message: Message) => message.clientMessageId ?? message.id;

function upsert(messages: Message[], message: Message): Message[] {
  const index = messages.findIndex((existing) => keyOf(existing) === keyOf(message));
  if (index === -1) return [...messages, message];
  // A late "sent" (the POST answer arriving after MessagesSeen) never undoes "seen".
  const status = messages[index].status === 'seen' ? 'seen' : message.status;
  return messages.map((existing, i) => (i === index ? { ...message, status } : existing));
}

// shortcut: Math.random UUID v4 — fine as a retry key (the server only matches it against your own messages), not for secrets.
function newClientMessageId() {
  return 'xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx'.replace(/[xy]/g, (char) => {
    const random = Math.floor(Math.random() * 16);
    return (char === 'x' ? random : (random % 4) + 8).toString(16);
  });
}

/**
 * One 1-to-1 thread in a room: loads it, marks it read (clears its unread count), receives new
 * messages live, and sends with optimistic "sending" → sent / failed (with retry).
 */
export function useThread(roomId: string, participantId: string) {
  const { user, refresh } = useChat();
  const userId = user?.id;
  const [state, setState] = useState<ThreadState>({ kind: 'loading' });
  const [attempt, setAttempt] = useState(0);
  /** Why the server refused the last send (shown above the composer). */
  const [notice, setNotice] = useState<string | null>(null);

  const threadId = state.kind === 'loaded' ? state.threadId : null;

  useEffect(() => {
    let cancelled = false;
    chatService
      .getThread(roomId, participantId)
      .then((thread) => {
        if (cancelled) return;
        // A reload (after a reconnect) keeps messages still sending or failed on this phone.
        setState((current) => {
          const local = current.kind === 'loaded' ? current.messages.filter((m) => m.status === 'sending' || m.status === 'failed') : [];
          return { kind: 'loaded', threadId: thread.threadId, messages: local.reduce(upsert, thread.messages) };
        });
        return chatService.markSeen(roomId, participantId).then(refresh);
      })
      .catch((error: unknown) => {
        if (!cancelled) {
          setState({ kind: 'error', message: error instanceof Error ? error.message : 'Couldn’t load messages.' });
        }
      });
    return () => {
      cancelled = true;
    };
  }, [roomId, participantId, attempt, refresh]);

  // Messages may have been missed while the live connection was down.
  useEffect(() => chatService.onReconnected(() => setAttempt((count) => count + 1)), []);

  // Live messages and status changes for this thread. Their messages are read straight away.
  useEffect(() => {
    if (!threadId) return undefined;
    return chatService.onMessage((message) => {
      if (message.threadId !== threadId) return;
      setState((current) => (current.kind === 'loaded' ? { ...current, messages: upsert(current.messages, message) } : current));
      if (message.senderId === participantId && message.status !== 'seen') {
        chatService.markSeen(roomId, participantId).catch(() => undefined);
      }
    });
  }, [threadId, roomId, participantId]);

  function update(message: Message) {
    setState((current) => (current.kind === 'loaded' ? { ...current, messages: upsert(current.messages, message) } : current));
  }

  function deliver(message: Message) {
    update({ ...message, status: 'sending' });
    setNotice(null);
    chatService
      .sendMessage(roomId, participantId, message.text, keyOf(message))
      .then(update)
      .catch((error: unknown) => {
        update({ ...message, status: 'failed' });
        // The reload after it (refresh) drops the person or makes the room read-only.
        if (error instanceof ApiError && error.code && REFUSED.includes(error.code)) setNotice(error.message);
      })
      .finally(refresh);
  }

  /** Returns false when the text can't be sent (blank or too long). */
  function send(text: string): boolean {
    if (!threadId || !userId || validateMessage(text)) return false;
    const clientMessageId = newClientMessageId();
    deliver({
      id: clientMessageId,
      clientMessageId,
      roomId,
      threadId,
      senderId: userId,
      text: text.trim(),
      sentAt: new Date().toISOString(),
      status: 'sending',
    });
    return true;
  }

  function retry() {
    setState({ kind: 'loading' });
    setAttempt((count) => count + 1);
  }

  return { state, notice, send, resend: deliver, retry };
}
