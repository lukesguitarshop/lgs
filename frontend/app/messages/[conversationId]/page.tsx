'use client';

import { useState, useEffect, useRef, Suspense } from 'react';
import Image from 'next/image';
import Link from 'next/link';
import { useParams, useSearchParams } from 'next/navigation';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { StateBlock } from '@/components/ui/state-block';
import { Button } from '@/components/ui/button';
import { ArrowLeft, Loader2, MessageSquare, Send, User, Tag, Paperclip, X, Check, CheckCheck, Copy, Pencil, Trash2 } from 'lucide-react';
import { useAuth } from '@/contexts/AuthContext';
import { api } from '@/lib/api';
import { getAuthHeaders } from '@/lib/auth';
import { linkifyText } from '@/lib/utils';
import { MakeOfferModal } from '@/components/offers/MakeOfferModal';

interface Message {
  id: string;
  conversationId: string;
  senderId: string;
  recipientId: string;
  listingId: string | null;
  messageText: string;
  imageUrls?: string[];
  createdAt: string;
  isRead: boolean;
  isMine: boolean;
  type: 'text' | 'offer' | 'accept' | 'decline' | 'expire' | 'counter';
  offerAmount?: number;
  /** Owner only: set on a message a guest seller wrote in this thread, e.g. "Seller: Sam". */
  senderLabel?: string | null;
}

interface Conversation {
  id: string;
  otherUserId: string | null;
  otherUserName: string;
  listingId: string | null;
  listingTitle: string | null;
  listingImage: string | null;
  lastMessage: string | null;
  lastMessageAt: string | null;
  createdAt: string;
  unreadCount: number;
  // Offer fields
  activeOfferAmount?: number;
  activeOfferBy?: string;
  pendingActionBy?: 'buyer' | 'seller';
  offerExpiresAt?: string;
  offerStatus?: 'active' | 'accepted' | 'declined' | 'expired';
  acceptedAmount?: number;
}

function formatTime(dateString: string): string {
  const date = new Date(dateString);
  return date.toLocaleTimeString('en-US', {
    hour: 'numeric',
    minute: '2-digit',
  });
}

function formatDate(dateString: string): string {
  const date = new Date(dateString);
  const today = new Date();
  const yesterday = new Date(today);
  yesterday.setDate(yesterday.getDate() - 1);

  if (date.toDateString() === today.toDateString()) {
    return 'Today';
  }
  if (date.toDateString() === yesterday.toDateString()) {
    return 'Yesterday';
  }
  return date.toLocaleDateString('en-US', {
    month: 'short',
    day: 'numeric',
    year: date.getFullYear() !== today.getFullYear() ? 'numeric' : undefined,
  });
}

function shouldShowDateSeparator(currentMsg: Message, prevMsg: Message | null): boolean {
  if (!prevMsg) return true;
  const currentDate = new Date(currentMsg.createdAt).toDateString();
  const prevDate = new Date(prevMsg.createdAt).toDateString();
  return currentDate !== prevDate;
}

function ConversationPageContent() {
  const params = useParams();
  const searchParams = useSearchParams();
  const conversationId = params.conversationId as string;
  const fromAdmin = searchParams.get('from') === 'admin';
  const fromListing = searchParams.get('from') === 'listing';
  const listingIdParam = searchParams.get('listingId');
  const { isAuthenticated, isLoading: authLoading, setShowLoginModal, isAdmin } = useAuth();
  const [copied, setCopied] = useState(false);
  const [messages, setMessages] = useState<Message[]>([]);
  const [conversation, setConversation] = useState<Conversation | null>(null);
  const [isLoading, setIsLoading] = useState(true);
  const [isSending, setIsSending] = useState(false);
  const [newMessage, setNewMessage] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [showOfferModal, setShowOfferModal] = useState(false);
  const [listingPrice, setListingPrice] = useState<{ price: number; currency: string } | null>(null);
  const [isActioning, setIsActioning] = useState(false);
  const messagesEndRef = useRef<HTMLDivElement>(null);
  const textareaRef = useRef<HTMLTextAreaElement>(null);
  const fileInputRef = useRef<HTMLInputElement>(null);
  const [selectedImages, setSelectedImages] = useState<File[]>([]);
  const [imagePreviews, setImagePreviews] = useState<string[]>([]);
  const [lightboxUrl, setLightboxUrl] = useState<string | null>(null);
  const MAX_MESSAGE_LENGTH = 2000;

  const scrollToBottom = () => {
    messagesEndRef.current?.scrollIntoView({ behavior: 'smooth' });
  };

  // Lock body scroll when lightbox is open
  useEffect(() => {
    if (lightboxUrl) {
      document.body.style.overflow = 'hidden';
    } else {
      document.body.style.overflow = '';
    }
    return () => { document.body.style.overflow = ''; };
  }, [lightboxUrl]);

  // Fetch conversation details
  useEffect(() => {
    if (authLoading || !isAuthenticated) return;

    const fetchConversation = async () => {
      try {
        const conversations = await api.authGet<Conversation[]>('/messages/conversations');
        const conv = conversations.find(c => c.id === conversationId);
        setConversation(conv || null);
      } catch (error) {
        console.error('Failed to fetch conversation:', error);
      }
    };

    fetchConversation();
  }, [conversationId, authLoading, isAuthenticated]);

  // Fetch listing price when there's a listing context
  useEffect(() => {
    if (!conversation?.listingId) {
      setListingPrice(null);
      return;
    }

    const fetchListingPrice = async () => {
      try {
        const listing = await api.get<{ price: number; currency: string; disabled?: boolean }>(`/listings/${conversation.listingId}`);
        // Set price if listing exists (even if disabled - needed for counter offers)
        if (listing && listing.price) {
          setListingPrice({ price: listing.price, currency: listing.currency });
        } else {
          setListingPrice(null);
        }
      } catch {
        // Silently handle - listing may be deleted
        setListingPrice(null);
      }
    };

    fetchListingPrice();
  }, [conversation?.listingId]);

  // Fetch messages
  useEffect(() => {
    if (authLoading) return;

    if (!isAuthenticated) {
      setIsLoading(false);
      return;
    }

    const fetchMessages = async () => {
      try {
        const data = await api.authGet<Message[]>(`/messages/conversation/${conversationId}`);
        setMessages(data);
        setError(null);
      } catch (error) {
        console.error('Failed to fetch messages:', error);
        setError('Failed to load messages');
      } finally {
        setIsLoading(false);
      }
    };

    fetchMessages();

    // Poll for new messages every 5 seconds
    const interval = setInterval(fetchMessages, 5000);
    return () => clearInterval(interval);
  }, [conversationId, isAuthenticated, authLoading]);

  // Scroll to bottom only when a new message actually arrives (or on first load).
  // The 5s poll replaces the messages array every time, so keying on the array
  // itself would yank the page back down every few seconds.
  const lastMessageId = messages.length > 0 ? messages[messages.length - 1].id : null;
  useEffect(() => {
    if (lastMessageId) scrollToBottom();
  }, [lastMessageId]);

  // Offer state (whose turn, the active amount, accepted) lives on the conversation, which
  // is otherwise only loaded once. Reload it whenever a new message lands, so an offer,
  // counter or acceptance from the other side shows its buttons without a page refresh.
  useEffect(() => {
    if (!lastMessageId || !isAuthenticated) return;
    let cancelled = false;
    api.authGet<Conversation[]>('/messages/conversations')
      .then(convs => {
        const updated = convs.find(c => c.id === conversationId);
        if (!cancelled && updated) setConversation(updated);
      })
      .catch(() => { /* keep what we have; the next message retries */ });
    return () => { cancelled = true; };
  }, [lastMessageId, conversationId, isAuthenticated]);

  const handleSendMessage = async (e: React.FormEvent) => {
    e.preventDefault();

    if ((!newMessage.trim() && selectedImages.length === 0) || isSending || !conversation?.otherUserId) return;

    setIsSending(true);
    setError(null);

    try {
      let sentMessage: Message;

      if (selectedImages.length > 0) {
        // Use FormData for image uploads
        const formData = new FormData();
        formData.append('recipientId', conversation.otherUserId);
        formData.append('messageText', newMessage.trim());
        if (conversation.listingId) {
          formData.append('listingId', conversation.listingId);
        }
        selectedImages.forEach((image) => {
          formData.append('images', image);
        });

        const apiBaseUrl = process.env.NEXT_PUBLIC_API_BASE_URL || 'http://localhost:5000/api';
        const response = await fetch(`${apiBaseUrl}/messages/with-images`, {
          method: 'POST',
          headers: getAuthHeaders(),
          body: formData,
        });

        if (!response.ok) {
          const errorData = await response.json().catch(() => ({}));
          throw new Error(errorData.error || 'Failed to send message');
        }

        sentMessage = await response.json();
      } else {
        sentMessage = await api.authPost<Message>('/messages', {
          recipientId: conversation.otherUserId,
          messageText: newMessage.trim(),
          listingId: conversation.listingId,
        });
      }

      setMessages(prev => [...prev, sentMessage]);
      setNewMessage('');
      setSelectedImages([]);
      setImagePreviews([]);
      textareaRef.current?.focus();
    } catch (error) {
      console.error('Failed to send message:', error);
      const errorMessage = error instanceof Error ? error.message : 'Failed to send message';
      setError(errorMessage);
    } finally {
      setIsSending(false);
    }
  };

  const handleImageSelect = (e: React.ChangeEvent<HTMLInputElement>) => {
    const files = Array.from(e.target.files || []);
    if (files.length === 0) return;

    // Limit to 4 images total
    const remainingSlots = 4 - selectedImages.length;
    const newFiles = files.slice(0, remainingSlots);

    setSelectedImages(prev => [...prev, ...newFiles]);

    // Create previews
    newFiles.forEach(file => {
      const reader = new FileReader();
      reader.onload = (e) => {
        setImagePreviews(prev => [...prev, e.target?.result as string]);
      };
      reader.readAsDataURL(file);
    });

    // Reset input
    if (fileInputRef.current) {
      fileInputRef.current.value = '';
    }
  };

  const removeImage = (index: number) => {
    setSelectedImages(prev => prev.filter((_, i) => i !== index));
    setImagePreviews(prev => prev.filter((_, i) => i !== index));
  };

  const handleMessageChange = (e: React.ChangeEvent<HTMLTextAreaElement>) => {
    const value = e.target.value;
    if (value.length <= MAX_MESSAGE_LENGTH) {
      setNewMessage(value);
    }
  };

  const refreshConversation = async () => {
    const convs = await api.authGet<Conversation[]>('/messages/conversations');
    const updated = convs.find(c => c.id === conversationId);
    if (updated) setConversation(updated);
  };

  const refreshMessages = async () => {
    const updatedMessages = await api.authGet<Message[]>(`/messages/conversation/${conversationId}`);
    setMessages(updatedMessages);
  };

  // Admin only: rewrite one of my own messages. No "edited" marker anywhere.
  const handleEditMessage = async (messageId: string, text: string) => {
    setError(null);
    try {
      await api.authPut(`/messages/${messageId}`, { messageText: text });
      setMessages(prev => prev.map(m => (m.id === messageId ? { ...m, messageText: text } : m)));
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Failed to edit message');
      throw err;
    }
  };

  // Admin only: remove one of my own messages for good. It simply disappears from the
  // thread, for the customer too on their next refresh.
  const handleDeleteMessage = async (messageId: string) => {
    setError(null);
    try {
      await api.authDelete(`/messages/${messageId}`);
      setMessages(prev => prev.filter(m => m.id !== messageId));
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Failed to delete message');
    }
  };

  // Admin only: copy the whole chat as `Me: "..."` / `Customer: "..."` lines.
  const handleCopyChat = async () => {
    try {
      // The page only polls the latest 50; pull the full thread when it may be longer.
      const all = messages.length < 50
        ? messages
        : await api.authGet<Message[]>(`/messages/conversation/${conversationId}?limit=1000`);
      const transcript = all
        .map(m => {
          const images = m.imageUrls?.length ? `[${m.imageUrls.length} image(s)]` : '';
          const text = [m.messageText, images].filter(Boolean).join(' ');
          return `${m.senderLabel ?? (m.isMine ? 'Me' : 'Customer')}: "${text}"`;
        })
        .join('\n');
      await navigator.clipboard.writeText(transcript);
      setCopied(true);
      setTimeout(() => setCopied(false), 2000);
    } catch {
      setError('Failed to copy chat');
    }
  };

  const handleAcceptOffer = async () => {
    if (!conversationId || isActioning) return;

    setIsActioning(true);
    setError(null);
    try {
      await api.authPost(`/messages/conversations/${conversationId}/accept`, {});
      await refreshMessages();
      await refreshConversation();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Failed to accept offer');
    } finally {
      setIsActioning(false);
    }
  };

  const handleDeclineOffer = async () => {
    if (!conversationId || isActioning) return;

    setIsActioning(true);
    setError(null);
    try {
      await api.authPost(`/messages/conversations/${conversationId}/decline`, {});
      await refreshMessages();
      await refreshConversation();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Failed to decline offer');
    } finally {
      setIsActioning(false);
    }
  };

  // Called by the offer modal. Failures are thrown, not swallowed: the modal shows the
  // error itself, and would otherwise report "Offer sent" for an offer that was refused.
  const handleMakeOffer = async (amount: number) => {
    if (!conversationId) return;
    if (isActioning) throw new Error('Another offer action is still in progress.');

    setIsActioning(true);
    setError(null);
    try {
      // Use counter endpoint if there's an active offer, otherwise use regular offer endpoint
      const endpoint = conversation?.offerStatus === 'active'
        ? `/messages/conversations/${conversationId}/counter`
        : `/messages/conversations/${conversationId}/offer`;

      await api.authPost(endpoint, {
        offerAmount: amount,
      });
      await refreshMessages();
      await refreshConversation();
    } catch (err) {
      // The page may be out of date (the other side just acted); resync before reporting.
      await Promise.all([refreshMessages(), refreshConversation()]).catch(() => {});
      throw err;
    } finally {
      setIsActioning(false);
    }
  };

  // Determine if it's the user's turn to respond to an offer
  // If the other person sent the active offer, it's my turn to respond
  const isMyTurn = conversation?.offerStatus === 'active' &&
    conversation?.activeOfferBy === conversation?.otherUserId;

  // The active offer is the NEWEST offer message matching the conversation's active
  // amount and sender. Matching on amount and sender alone would also light up an older
  // offer for the same amount (e.g. $500 declined, then $500 offered again).
  let activeOfferMessageId: string | null = null;
  if (conversation?.offerStatus === 'active') {
    for (let i = messages.length - 1; i >= 0; i--) {
      const m = messages[i];
      if (m.type === 'offer' && m.offerAmount === conversation.activeOfferAmount && m.senderId === conversation.activeOfferBy) {
        activeOfferMessageId = m.id;
        break;
      }
    }
  }

  // An offer was countered when the next offer event after it is a counter, as opposed
  // to a decline, an expiry or an acceptance.
  const counteredOfferIds = new Set<string>();
  messages.forEach((m, i) => {
    if (m.type !== 'offer' || m.id === activeOfferMessageId) return;
    const next = messages.slice(i + 1).find(n => n.type !== 'text');
    if (next?.type === 'counter') counteredOfferIds.add(m.id);
  });

  // New offers are only possible when none is active or accepted; a counter only when it
  // is my turn. Offering in any other state is refused by the server.
  const canMakeOffer = conversation?.offerStatus !== 'active' && conversation?.offerStatus !== 'accepted';
  const canCounter = isMyTurn;

  if (authLoading || isLoading) {
    return (
      <div className="container mx-auto px-4 py-8">
        <div className="flex items-center justify-center min-h-[400px]">
          <Loader2 className="h-8 w-8 animate-spin text-muted-foreground" />
        </div>
      </div>
    );
  }

  if (!isAuthenticated) {
    return (
      <div className="container mx-auto px-4 py-8">
        <Link
          href={fromAdmin ? "/admin" : fromListing && listingIdParam ? `/listing/${listingIdParam}` : "/messages"}
          className="inline-flex items-center text-foreground hover:text-primary mb-6 transition-colors"
        >
          <ArrowLeft className="h-4 w-4 mr-2" />
          {fromAdmin ? 'Back to Admin Portal' : fromListing ? 'Back to listing' : 'Back to messages'}
        </Link>

        <Card className="p-12 text-center">
          <div className="flex flex-col items-center gap-4">
            <MessageSquare className="h-16 w-16 text-muted-foreground" />
            <h2 className="text-2xl font-semibold">Sign in to view messages</h2>
            <p className="text-muted-foreground">
              Create an account or sign in to read and send messages.
            </p>
            <Button
              onClick={() => setShowLoginModal(true)}
              className="bg-primary hover:bg-primary/90 text-primary-foreground"
            >
              Sign In
            </Button>
          </div>
        </Card>
      </div>
    );
  }

  return (
    <div className="container mx-auto px-4 py-8">
      <Link
        href={fromAdmin ? "/admin" : fromListing && listingIdParam ? `/listing/${listingIdParam}` : "/messages"}
        className="inline-flex items-center text-foreground hover:text-primary mb-6 transition-colors"
      >
        <ArrowLeft className="h-4 w-4 mr-2" />
        {fromAdmin ? 'Back to Admin Portal' : fromListing ? 'Back to listing' : 'Back to messages'}
      </Link>

      <div className="grid grid-cols-1 lg:grid-cols-3 gap-6">
        {/* Chat Area */}
        <div className="lg:col-span-2">
          <Card className="flex flex-col h-[600px]">
            {/* Chat Header */}
            <CardHeader className="border-b py-4">
              <div className="flex items-center gap-3">
                <div className="h-10 w-10 bg-muted rounded-full flex items-center justify-center">
                  <User className="h-5 w-5 text-muted-foreground" />
                </div>
                <div>
                  <CardTitle className="text-lg">
                    {conversation?.otherUserName || 'Conversation'}
                  </CardTitle>
                  {conversation?.listingTitle && (
                    <p className="text-sm text-muted-foreground">
                      Re: {conversation.listingTitle}
                    </p>
                  )}
                </div>
              </div>
            </CardHeader>

            {/* Messages Area */}
            <CardContent className="flex-1 overflow-y-auto p-4">
              {error && (
                <StateBlock variant="error" className="mb-4">{error}</StateBlock>
              )}

              {messages.length === 0 ? (
                <div className="flex flex-col items-center justify-center h-full text-center">
                  <MessageSquare className="h-12 w-12 text-muted-foreground mb-4" />
                  <p className="text-muted-foreground">
                    No messages yet. Start the conversation!
                  </p>
                </div>
              ) : (
                <div className="space-y-4">
                  {messages.map((message, index) => {
                    const prevMessage = index > 0 ? messages[index - 1] : null;
                    const showDateSeparator = shouldShowDateSeparator(message, prevMessage);

                    const isThisActiveOffer = message.id === activeOfferMessageId;
                    const wasCountered = counteredOfferIds.has(message.id);

                    return (
                      <div key={message.id}>
                        {showDateSeparator && (
                          <div className="flex items-center justify-center my-4">
                            <div className="bg-muted px-3 py-1 rounded-full text-xs text-foreground/70">
                              {formatDate(message.createdAt)}
                            </div>
                          </div>
                        )}
                        <MessageBubble
                          message={message}
                          isMyTurn={isMyTurn && isThisActiveOffer}
                          isActiveOffer={isThisActiveOffer}
                          wasCountered={wasCountered}
                          pendingActionBy={conversation?.pendingActionBy}
                          onAccept={handleAcceptOffer}
                          onDecline={handleDeclineOffer}
                          onCounter={() => setShowOfferModal(true)}
                          isActioning={isActioning}
                          onImageClick={setLightboxUrl}
                          onEdit={isAdmin ? handleEditMessage : undefined}
                          onDelete={isAdmin ? handleDeleteMessage : undefined}
                        />
                      </div>
                    );
                  })}
                  <div ref={messagesEndRef} />
                </div>
              )}
            </CardContent>

            {/* Message Input */}
            <div className="border-t p-4">
              {/* Offer Status Banner */}
              {conversation?.offerStatus === 'active' && (
                <div className="mb-3 p-3 bg-primary/10 border border-primary/30 rounded-lg">
                  <div className="text-sm text-primary">
                    <span className="font-medium">Active offer: </span>
                    {new Intl.NumberFormat('en-US', { style: 'currency', currency: 'USD', maximumFractionDigits: 0 }).format(conversation.activeOfferAmount || 0)}
                    {isMyTurn && <span className="ml-2 opacity-80">(Your turn to respond)</span>}
                  </div>
                </div>
              )}

              {conversation?.offerStatus === 'accepted' && (
                <StateBlock variant="success" label="Accepted" className="mb-3">
                  {new Intl.NumberFormat('en-US', { style: 'currency', currency: 'USD', maximumFractionDigits: 0 }).format(conversation.acceptedAmount || 0)}
                </StateBlock>
              )}

              {/* Make Offer Button */}
              {conversation?.listingId && listingPrice && canMakeOffer && (
                <div className="mb-3">
                  <Button
                    type="button"
                    variant="outline"
                    size="sm"
                    onClick={() => setShowOfferModal(true)}
                    className="flex items-center gap-1"
                  >
                    <Tag className="h-4 w-4" />
                    Make Offer
                  </Button>
                </div>
              )}

              {/* Image Previews */}
              {imagePreviews.length > 0 && (
                <div className="flex gap-2 mb-3 flex-wrap">
                  {imagePreviews.map((preview, index) => (
                    <div key={index} className="relative">
                      <img
                        src={preview}
                        alt={`Preview ${index + 1}`}
                        className="h-16 w-16 object-cover rounded-lg border border-border"
                      />
                      <button
                        type="button"
                        onClick={() => removeImage(index)}
                        className="absolute -top-2 -right-2 bg-foreground/70 text-background rounded-full p-0.5 hover:bg-foreground"
                      >
                        <X className="h-3 w-3" />
                      </button>
                    </div>
                  ))}
                </div>
              )}

              <form onSubmit={handleSendMessage} className="space-y-2">
                <div className="flex gap-2">
                  <div className="flex-1 relative">
                    <textarea
                      ref={textareaRef}
                      placeholder="Type a message..."
                      value={newMessage}
                      onChange={handleMessageChange}
                      disabled={isSending}
                      rows={2}
                      className="w-full resize-none rounded-md border border-input bg-background px-3 py-2 text-sm ring-offset-background placeholder:text-muted-foreground focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring focus-visible:ring-offset-2 disabled:cursor-not-allowed disabled:opacity-50"
                    />
                  </div>
                  <div className="flex flex-col gap-2">
                    <input
                      type="file"
                      ref={fileInputRef}
                      onChange={handleImageSelect}
                      accept="image/*"
                      multiple
                      className="hidden"
                    />
                    <Button
                      type="button"
                      variant="outline"
                      size="icon"
                      onClick={() => fileInputRef.current?.click()}
                      disabled={isSending || selectedImages.length >= 4}
                      title="Attach images (max 4)"
                    >
                      <Paperclip className="h-4 w-4" />
                    </Button>
                    <Button
                      type="submit"
                      disabled={(!newMessage.trim() && selectedImages.length === 0) || isSending}
                      className="bg-primary hover:bg-primary/90 text-primary-foreground"
                    >
                      {isSending ? (
                        <Loader2 className="h-4 w-4 animate-spin" />
                      ) : (
                        <Send className="h-4 w-4" />
                      )}
                    </Button>
                  </div>
                </div>
                <div className="flex items-center justify-between">
                  {isAdmin && messages.length > 0 ? (
                    <button
                      type="button"
                      onClick={handleCopyChat}
                      className="inline-flex items-center gap-1 text-xs text-muted-foreground hover:text-foreground transition-colors"
                      title="Copy entire chat"
                    >
                      {copied ? <Check className="h-3.5 w-3.5" /> : <Copy className="h-3.5 w-3.5" />}
                      {copied ? 'Copied' : 'Copy chat'}
                    </button>
                  ) : <span />}
                  <span className={`text-xs ${newMessage.length >= MAX_MESSAGE_LENGTH ? 'text-primary' : 'text-muted-foreground'}`}>
                    {newMessage.length}/{MAX_MESSAGE_LENGTH}
                  </span>
                </div>
              </form>
            </div>
          </Card>
        </div>

        {/* Sidebar - Listing Context */}
        {conversation?.listingId && (
          <div className="space-y-6">
            <Card>
              <CardHeader>
                <CardTitle className="text-lg">About this listing</CardTitle>
              </CardHeader>
              <CardContent>
                <Link href={`/listing/${conversation.listingId}`} className="block">
                  <div className="relative w-full aspect-square bg-gradient-to-br from-muted to-muted/50 rounded-lg overflow-hidden mb-4">
                    {conversation.listingImage ? (
                      <Image
                        src={conversation.listingImage}
                        alt={conversation.listingTitle || 'Listing'}
                        fill
                        className="object-cover hover:scale-105 transition-transform"
                      />
                    ) : (
                      <div className="w-full h-full flex items-center justify-center text-muted-foreground">
                        <span className="text-6xl">🎸</span>
                      </div>
                    )}
                  </div>
                </Link>

                <Link href={`/listing/${conversation.listingId}`}>
                  <h3 className="font-semibold text-lg mb-3 hover:text-primary transition-colors line-clamp-2">
                    {conversation.listingTitle}
                  </h3>
                </Link>

                <div className="space-y-2">
                  <Link href={`/listing/${conversation.listingId}`}>
                    <Button variant="outline" className="w-full">
                      View Listing
                    </Button>
                  </Link>
                  {listingPrice && (canMakeOffer || canCounter) && (
                    <Button
                      variant="outline"
                      className="w-full border-primary text-primary hover:bg-primary/5"
                      onClick={() => setShowOfferModal(true)}
                    >
                      <Tag className="h-4 w-4 mr-2" />
                      {canCounter ? 'Counter Offer' : 'Make an Offer'}
                    </Button>
                  )}
                </div>
              </CardContent>
            </Card>
          </div>
        )}
      </div>

      {/* Make Offer Modal */}
      {conversation?.listingId && (listingPrice || conversation?.activeOfferAmount) && (
        <MakeOfferModal
          open={showOfferModal}
          onOpenChange={setShowOfferModal}
          listing={{
            id: conversation.listingId,
            title: conversation.listingTitle || 'Listing',
            price: listingPrice?.price || conversation?.activeOfferAmount || 0,
            currency: listingPrice?.currency || 'USD',
          }}
          onOfferSubmit={handleMakeOffer}
          isCounter={conversation?.offerStatus === 'active' || conversation?.offerStatus === 'declined' || conversation?.offerStatus === 'expired'}
        />
      )}

      {/* Fullscreen Image Lightbox */}
      {lightboxUrl && (
        <div
          className="fixed inset-0 z-50 flex items-center justify-center bg-black/90 backdrop-blur-sm"
          onClick={() => setLightboxUrl(null)}
        >
          <button
            type="button"
            onClick={() => setLightboxUrl(null)}
            className="absolute top-4 right-4 z-10 p-2 rounded-full bg-black/50 text-white hover:bg-black/70 transition-colors"
            aria-label="Close"
          >
            <X className="h-6 w-6" />
          </button>
          <div
            className="w-full h-full flex items-center justify-center p-4 sm:p-8"
            onClick={(e) => e.stopPropagation()}
          >
            <img
              src={lightboxUrl}
              alt="Full size"
              className="max-w-full max-h-full object-contain rounded-lg select-none"
              style={{ touchAction: 'pinch-zoom' }}
              onClick={() => setLightboxUrl(null)}
            />
          </div>
        </div>
      )}
    </div>
  );
}

interface MessageBubbleProps {
  message: Message;
  isMyTurn?: boolean;
  isActiveOffer?: boolean;
  wasCountered?: boolean;
  pendingActionBy?: 'buyer' | 'seller';
  onAccept?: () => void;
  onDecline?: () => void;
  onCounter?: () => void;
  isActioning?: boolean;
  onImageClick?: (url: string) => void;
  onEdit?: (messageId: string, text: string) => Promise<void>;
  onDelete?: (messageId: string) => Promise<void>;
}

function formatPrice(amount: number): string {
  return new Intl.NumberFormat('en-US', {
    style: 'currency',
    currency: 'USD',
    maximumFractionDigits: 0,
  }).format(amount);
}

function MessageBubble({ message, isMyTurn, isActiveOffer, wasCountered, pendingActionBy, onAccept, onDecline, onCounter, isActioning, onImageClick, onEdit, onDelete }: MessageBubbleProps) {
  const [editText, setEditText] = useState<string | null>(null);
  const [isSavingEdit, setIsSavingEdit] = useState(false);
  const canEdit = !!onEdit && message.isMine && message.type === 'text';
  const canDelete = !!onDelete && message.isMine && message.type === 'text';
  const [isDeleting, setIsDeleting] = useState(false);

  const deleteMessage = async () => {
    if (!onDelete || isDeleting) return;
    if (!confirm('Delete this message for good? It disappears for the customer too, and cannot be undone.')) return;
    setIsDeleting(true);
    try {
      await onDelete(message.id);
    } finally {
      setIsDeleting(false);
    }
  };

  const saveEdit = async () => {
    const text = editText?.trim();
    if (!text || !onEdit) return;
    if (text === message.messageText) { setEditText(null); return; }
    setIsSavingEdit(true);
    try {
      await onEdit(message.id, text);
      setEditText(null);
    } catch {
      // error surfaced by the page; keep the editor open
    } finally {
      setIsSavingEdit(false);
    }
  };

  // Handle system messages (accept, decline, expire)
  if (message.type === 'accept') {
    return (
      <div className="flex justify-center my-4">
        <div className="label-mono flex items-center gap-2 bg-foreground px-4 py-2.5 text-background">
          <span>Offer accepted: {formatPrice(message.offerAmount || 0)}</span>
        </div>
      </div>
    );
  }

  if (message.type === 'decline') {
    return (
      <div className="flex justify-center my-4">
        <div className="label-mono bg-primary px-4 py-2.5 text-primary-foreground">
          Offer declined
        </div>
      </div>
    );
  }

  if (message.type === 'expire') {
    return (
      <div className="flex justify-center my-4">
        <div className="bg-muted text-foreground/70 px-4 py-2 rounded-full text-sm font-medium">
          Offer expired
        </div>
      </div>
    );
  }

  if (message.type === 'counter') {
    return (
      <div className="flex justify-center my-4">
        <div className="label-mono bg-muted-foreground px-4 py-2.5 text-foreground">
          Offer countered
        </div>
      </div>
    );
  }

  // Handle offer messages
  if (message.type === 'offer') {
    return (
      <div className={`flex ${message.isMine ? 'justify-end' : 'justify-start'}`}>
        <div className={`max-w-[80%] rounded-lg p-4 ${
          message.isMine ? 'bg-primary text-primary-foreground' : 'bg-muted text-foreground border border-foreground/25'
        }`}>
          <div className="text-xs uppercase tracking-wide opacity-75 mb-1">
            {message.isMine ? 'Your Offer' : 'Their Offer'}
          </div>
          <div className="text-2xl">
            {formatPrice(message.offerAmount || 0)}
          </div>
          {wasCountered && (
            <p className={`text-xs mt-1 ${message.isMine ? 'text-primary-foreground/70' : 'text-foreground/70'}`}>
              Countered
            </p>
          )}
          {isActiveOffer && !wasCountered && pendingActionBy && (
            <p className={`text-xs mt-1 ${message.isMine ? 'text-primary-foreground/70' : 'text-foreground/70'}`}>
              {pendingActionBy === 'buyer' ? 'Waiting for buyer to respond' : 'Waiting for seller to respond'}
            </p>
          )}
          <div className={`flex items-center gap-1 text-xs mt-2 ${message.isMine ? 'text-primary-foreground/70 justify-end' : 'text-foreground/70'}`}>
            <span>{formatTime(message.createdAt)}</span>
            {message.isMine && (
              message.isRead
                ? <CheckCheck className="h-3.5 w-3.5 text-primary-foreground/70" />
                : <Check className="h-3.5 w-3.5" />
            )}
          </div>
          {!message.isMine && isMyTurn && isActiveOffer && !wasCountered && (
            // Three buttons side by side overflow the bubble on a phone, so there Accept
            // takes a full row with Counter and Decline sharing the row below.
            <div className="grid grid-cols-2 gap-2 mt-3 sm:flex">
              <Button
                size="sm"
                onClick={onAccept}
                disabled={isActioning}
                className="col-span-2 bg-foreground hover:bg-foreground/90 text-background"
              >
                Accept
              </Button>
              <Button
                size="sm"
                onClick={onCounter}
                disabled={isActioning}
                className="bg-background hover:bg-muted text-foreground border border-foreground/25"
              >
                Counter
              </Button>
              <Button
                size="sm"
                onClick={onDecline}
                disabled={isActioning}
                className="bg-primary hover:bg-primary/90 text-primary-foreground"
              >
                Decline
              </Button>
            </div>
          )}
        </div>
      </div>
    );
  }

  // Regular text message. One a guest seller wrote sits on the shop's side of the thread,
  // which is where the customer sees it, in its own colour and under the seller's name.
  const fromSeller = !!message.senderLabel;
  return (
    <div className={`flex ${message.isMine || fromSeller ? 'justify-end' : 'justify-start'}`}>
      <div
        className={`max-w-[80%] rounded-lg px-4 py-2 ${
          message.isMine
            ? 'bg-primary text-primary-foreground'
            : fromSeller
              ? 'bg-blue-50 text-foreground border border-blue-300'
              : 'bg-muted text-foreground border border-foreground/25'
        }`}
      >
        {fromSeller && (
          <p className="mb-1 text-xs font-semibold text-blue-800">{message.senderLabel}</p>
        )}
        {/* Display images if present */}
        {message.imageUrls && message.imageUrls.length > 0 && (
          <div className={`grid gap-2 mb-2 ${message.imageUrls.length === 1 ? 'grid-cols-1' : 'grid-cols-2'}`}>
            {message.imageUrls.map((url, index) => (
              <button
                key={index}
                type="button"
                onClick={() => onImageClick?.(url)}
                className="block cursor-zoom-in"
              >
                <img
                  src={url}
                  alt={`Attachment ${index + 1}`}
                  className="rounded-lg max-h-48 w-full object-cover hover:opacity-90 transition-opacity"
                />
              </button>
            ))}
          </div>
        )}
        {editText !== null ? (
          <div className="min-w-[220px]">
            <textarea
              autoFocus
              value={editText}
              onChange={(e) => setEditText(e.target.value)}
              onKeyDown={(e) => {
                if (e.key === 'Escape') setEditText(null);
                if (e.key === 'Enter' && !e.shiftKey) { e.preventDefault(); saveEdit(); }
              }}
              rows={3}
              disabled={isSavingEdit}
              className="w-full resize-none rounded-md border border-input bg-background px-2 py-1 text-sm text-foreground"
            />
            <div className="flex justify-end gap-3 text-xs mt-1">
              <button type="button" onClick={() => setEditText(null)} disabled={isSavingEdit} className="opacity-80 hover:opacity-100">
                Cancel
              </button>
              <button type="button" onClick={saveEdit} disabled={isSavingEdit || !editText.trim()} className="font-semibold hover:underline disabled:opacity-50">
                {isSavingEdit ? 'Saving...' : 'Save'}
              </button>
            </div>
          </div>
        ) : message.messageText && (
          <p className="text-sm whitespace-pre-wrap break-words">{linkifyText(message.messageText)}</p>
        )}
        <div
          className={`flex items-center gap-1 text-xs mt-1 ${
            message.isMine ? 'text-primary-foreground/70 justify-end' : 'text-foreground/70'
          }`}
        >
          {canEdit && editText === null && (
            <button
              type="button"
              onClick={() => setEditText(message.messageText)}
              className="mr-1 opacity-70 hover:opacity-100"
              title="Edit message"
              aria-label="Edit message"
            >
              <Pencil className="h-3 w-3" />
            </button>
          )}
          {canDelete && editText === null && (
            <button
              type="button"
              onClick={deleteMessage}
              disabled={isDeleting}
              className="mr-1 opacity-70 hover:opacity-100 disabled:opacity-40"
              title="Delete message"
              aria-label="Delete message"
            >
              <Trash2 className="h-3 w-3" />
            </button>
          )}
          <span>{formatTime(message.createdAt)}</span>
          {message.isMine && (
            message.isRead
              ? <CheckCheck className="h-3.5 w-3.5 text-primary-foreground/70" />
              : <Check className="h-3.5 w-3.5" />
          )}
        </div>
      </div>
    </div>
  );
}

export default function ConversationPage() {
  return (
    <Suspense fallback={
      <div className="container mx-auto px-4 py-8">
        <div className="flex items-center justify-center min-h-[400px]">
          <Loader2 className="h-8 w-8 animate-spin text-muted-foreground" />
        </div>
      </div>
    }>
      <ConversationPageContent />
    </Suspense>
  );
}
