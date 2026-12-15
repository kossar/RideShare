const UNREAD_MESSAGES_CHANGED_EVENT = "rideshare:unread-messages-changed";

export function notifyUnreadMessagesChanged(): void {
  if (typeof window !== "undefined") {
    window.dispatchEvent(new CustomEvent(UNREAD_MESSAGES_CHANGED_EVENT));
  }
}

export function subscribeUnreadMessagesChanged(handler: () => void): () => void {
  if (typeof window === "undefined") {
    return () => {};
  }
  window.addEventListener(UNREAD_MESSAGES_CHANGED_EVENT, handler);
  return () => {
    window.removeEventListener(UNREAD_MESSAGES_CHANGED_EVENT, handler);
  };
}
