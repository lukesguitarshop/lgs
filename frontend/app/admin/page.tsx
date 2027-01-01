'use client';

import { useState, useEffect, useRef, useCallback } from 'react';
import Link from 'next/link';
import Image from 'next/image';
import { useRouter } from 'next/navigation';
import dynamic from 'next/dynamic';
import { api } from '@/lib/api';
import { useCachedState } from '@/lib/admin-cache';
import { Button } from '@/components/ui/button';
import {
  Dialog,
  DialogContent,
  DialogHeader,
  DialogTitle,
  DialogFooter,
} from '@/components/ui/dialog';
import { Input } from '@/components/ui/input';
import { ResponsiveTable, type ResponsiveColumn } from '@/components/ui/responsive-table';
import { CopyButton } from '@/components/ui/copy-button';
import { Tabs, TabsContent } from '@/components/ui/tabs';
import { ArrowLeft, Loader2, Play, CheckCircle, XCircle, ShieldX, ToggleLeft, ToggleRight, Pencil, Check, X, Tag, Filter, MessageSquare, Send, Circle, ExternalLink, Receipt, ChevronDown, ChevronUp, ChevronLeft, ChevronRight, Search, Copy, Trash2, Download, FileSpreadsheet, Bookmark, ClipboardList, DollarSign, Zap, Plus } from 'lucide-react';
import { htmlToPlainText, getFullQualityUrl } from '@/lib/html-text';
import { appLink } from '@/lib/app-links';
import { buyerDisplayName, isHandedOver, isInPersonOrder, paymentLabel } from '@/lib/orders';
import { filterOrders, NO_ORDER_FILTERS, type OrderFilterState } from '@/lib/order-filters';
import { OrderQuickFilters } from '@/components/admin/OrderQuickFilters';
import { OrderSourceSwitch, type OrderSource } from '@/components/admin/OrderSourceSwitch';
import { useAuth } from '@/contexts/AuthContext';
import { getAuthHeaders } from '@/lib/auth';
import { useToast } from '@/components/ui/toast';
import { setAdminTab, useAdminTab } from '@/lib/admin-nav';

// Nothing below is needed to draw the page: each is a tab or a dialog that most visits
// never open, and the export ones pull in the spreadsheet, zip and marketplace-vocabulary
// code. Loading them on first use keeps all of that out of what the page has to download
// and parse before it can show the listings.
const TabSpinner = () => (
  <div className="flex justify-center py-8">
    <Loader2 className="h-8 w-8 animate-spin text-gray-400" />
  </div>
);
const UsersTab = dynamic(() => import('@/components/admin/UsersTab').then(m => m.UsersTab), {
  ssr: false,
  loading: TabSpinner,
});
const NewMessageModal = dynamic(
  () => import('@/components/admin/NewMessageModal').then(m => m.NewMessageModal),
  { ssr: false },
);
const SweetwaterExportModal = dynamic(
  () => import('@/components/admin/SweetwaterExportModal').then(m => m.SweetwaterExportModal),
  { ssr: false },
);
const EbayExportModal = dynamic(
  () => import('@/components/admin/EbayExportModal').then(m => m.EbayExportModal),
  { ssr: false },
);
const ReservationDialog = dynamic(
  () => import('@/components/admin/ReservationDialog').then(m => m.ReservationDialog),
  { ssr: false },
);
const NewListingDialog = dynamic(
  () => import('@/components/admin/NewListingDialog').then(m => m.NewListingDialog),
  { ssr: false },
);
const AnalyticsTab = dynamic(() => import('@/components/admin/AnalyticsTab').then(m => m.AnalyticsTab), {
  ssr: false,
  loading: TabSpinner,
});

const ReverbOrdersTab = dynamic(() => import('@/components/admin/ReverbOrdersTab').then(m => m.ReverbOrdersTab), {
  ssr: false,
  loading: TabSpinner,
});

const BookSalesTab = dynamic(() => import('@/components/admin/BookSalesTab').then(m => m.BookSalesTab), {
  ssr: false,
  loading: TabSpinner,
});

const EbayOrdersTab = dynamic(() => import('@/components/admin/EbayOrdersTab').then(m => m.EbayOrdersTab), {
  ssr: false,
  loading: TabSpinner,
});

// Kestrel caps the request line at 8KB; a 24-character id plus a comma keeps this well under.
const FULL_LISTING_BATCH = 100;

interface ScraperResponse {
  success: boolean;
  message: string;
  output?: string[];
  errors?: string[];
  error?: string;
}

interface AdminListing {
  id: string;
  listing_title: string;
  description: string | null;
  condition: string;
  images: string[];
  price: number;
  currency: string;
  disabled: boolean;
  featured: boolean;
  /** Set when the guitar belongs to a guest seller rather than the shop. */
  seller_id?: string | null;
  seller_name?: string | null;
  /** Unique visitors per day, summed. Counted since view tracking shipped. */
  view_count: number;
  /** Customers who currently have this guitar favorited. */
  watcher_count: number;
  is_reserved: boolean;
  reservation_id: string | null;
  reservation_type: string | null;
  reservation_type_label: string | null;
  reservation_status: string | null;
  reservation_user_name: string | null;
  reservation_unassigned: boolean;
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
}

interface ConversationOffer {
  id: string;
  buyerId: string;
  buyerName: string;
  buyerEmail: string | null;
  listingId: string | null;
  listingTitle: string | null;
  listingImage: string | null;
  listingPrice: number | null;
  activeOfferAmount: number | null;
  activeOfferBy: string | null;
  pendingActionBy: string | null;
  offerExpiresAt: string | null;
  offerStatus: string | null;
  acceptedAmount: number | null;
  lastMessage: string | null;
  lastMessageAt: string | null;
  createdAt: string;
}

interface AdminOrderItem {
  listingId: string;
  listingTitle: string;
  price: number;
  currency: string;
  quantity: number;
}

interface AdminOrderShippingAddress {
  fullName: string;
  line1: string;
  line2: string | null;
  city: string;
  state: string;
  postalCode: string;
  country: string;
}

interface AdminOrder {
  id: string;
  paymentMethod: string;
  orderType?: string;
  source?: string;
  fulfillment?: string;
  needsDetails?: boolean;
  hasAccount?: boolean;
  buyerPhone?: string | null;
  items: AdminOrderItem[];
  shippingAddress: AdminOrderShippingAddress;
  totalAmount: number;
  currency: string;
  status: string;
  createdAt: string;
  buyerName: string;
  buyerEmail: string;
  trackingCarrier: string | null;
  trackingNumber: string | null;
}

function formatTimeAgo(dateString: string | null): string {
  if (!dateString) return '';

  const date = new Date(dateString);
  const now = new Date();
  const diffMs = now.getTime() - date.getTime();
  const diffMins = Math.floor(diffMs / 60000);
  const diffHours = Math.floor(diffMs / 3600000);
  const diffDays = Math.floor(diffMs / 86400000);

  if (diffMins < 1) return 'Just now';
  if (diffMins < 60) return `${diffMins}m ago`;
  if (diffHours < 24) return `${diffHours}h ago`;
  if (diffDays < 7) return `${diffDays}d ago`;

  return date.toLocaleDateString('en-US', {
    month: 'short',
    day: 'numeric',
  });
}

// Where each Export All file gets uploaded.
const BULK_UPLOAD_PAGES = [
  'https://www.facebook.com/marketplace/create/bulk',
  'https://www.sweetwater.com/used/account/listings/bulk',
  'https://www.ebay.com/sh/reports/uploads',
];

// My-listings page on each marketplace, opened when a guitar is disabled so it
// can be taken down everywhere else too.
const MARKETPLACE_LISTINGS_PAGES = [
  { name: 'eBay', url: 'https://www.ebay.com/mys/active' },
  { name: 'Sweetwater', url: 'https://www.sweetwater.com/used/account/listings?%2Faccount%2Flistings=' },
  { name: 'Facebook', url: 'https://www.facebook.com/marketplace/you/selling?referral_surface=seller_hub&status[0]=IN_STOCK' },
  { name: 'Reverb', url: 'https://reverb.com/my/selling/listings?state=live' },
];

// Phones and tablets block all but one pop-up per tap, so there the marketplace
// pages are offered as links to tap instead of being opened automatically.
const isPhoneOrTablet = () =>
  window.matchMedia('(pointer: coarse), (max-width: 767px)').matches;

export default function AdminPage() {
  const { isAdmin, isLoading, isAuthenticated, setShowLoginModal } = useAuth();
  const { showToast } = useToast();
  const router = useRouter();
  const [deactivatePrompt, setDeactivatePrompt] = useState<
    { transactionId: string | null; showMarketplaceLinks: boolean } | null
  >(null);
  const [loading, setLoading] = useState(false);
  const [result, setResult] = useState<ScraperResponse | null>(null);
  // The four lists are kept across visits (see admin-cache), so coming back to this page
  // shows them at once and refreshes underneath. A list with nothing cached starts in
  // the loading state, so it opens on a spinner rather than a flash of "nothing here".
  const [listings, setListings, hadListings] = useCachedState<AdminListing[]>('admin:listings', []);
  const [loadingListings, setLoadingListings] = useState(!hadListings);
  const [openingFinancesId, setOpeningFinancesId] = useState<string | null>(null);
  const [togglingId, setTogglingId] = useState<string | null>(null);
  const [reservingListing, setReservingListing] = useState<
    { id: string; title: string; price: number } | null
  >(null);
  const [editingPriceId, setEditingPriceId] = useState<string | null>(null);
  const [editPriceValue, setEditPriceValue] = useState<string>('');
  const [savingPriceId, setSavingPriceId] = useState<string | null>(null);
  const [conversationOffers, setConversationOffers, hadOffers] = useCachedState<ConversationOffer[]>('admin:offers', []);
  const [loadingOffers, setLoadingOffers] = useState(!hadOffers);
  const [offerStatusFilter, setOfferStatusFilter] = useState<string>('all');
  const [conversations, setConversations, hadConversations] = useCachedState<Conversation[]>('admin:conversations', []);
  const [loadingConversations, setLoadingConversations] = useState(!hadConversations);
  const [orders, setOrders, hadOrders] = useCachedState<AdminOrder[]>('admin:orders', []);
  const [loadingOrders, setLoadingOrders] = useState(!hadOrders);
  const [orderFilters, setOrderFilters] = useState<OrderFilterState>(NO_ORDER_FILTERS);
  const [orderSource, setOrderSource] = useState<OrderSource>('shop');
  const [expandedOrderId, setExpandedOrderId] = useState<string | null>(null);
  const [expandedOrderItems, setExpandedOrderItems] = useState<string | null>(null);
  const [editingTrackingId, setEditingTrackingId] = useState<string | null>(null);
  const [trackingCarrier, setTrackingCarrier] = useState<string>('');
  const [trackingNumber, setTrackingNumber] = useState<string>('');
  const [savingTracking, setSavingTracking] = useState(false);
  const [cancellingOrderId, setCancellingOrderId] = useState<string | null>(null);
  const [replyingToId, setReplyingToId] = useState<string | null>(null);
  const [replyText, setReplyText] = useState('');
  const [sendingReply, setSendingReply] = useState(false);
  const replyInputRef = useRef<HTMLInputElement>(null);
  // Shared with the desktop sidebar, which switches these tabs from any admin page.
  const activeTab = useAdminTab('operations');
  const [showNewMessageModal, setShowNewMessageModal] = useState(false);
  // Dialogs are mounted from the first time they are opened (and stay mounted, so they
  // still animate shut), which is what lets their code load on demand.
  const [newMessageModalUsed, setNewMessageModalUsed] = useState(false);
  if (showNewMessageModal && !newMessageModalUsed) setNewMessageModalUsed(true);
  const [reservationDialogUsed, setReservationDialogUsed] = useState(false);
  if (reservingListing && !reservationDialogUsed) setReservationDialogUsed(true);
  const [deletingId, setDeletingId] = useState<string | null>(null);
  const [newListingOpen, setNewListingOpen] = useState(false);
  const [newListingDialogUsed, setNewListingDialogUsed] = useState(false);
  if (newListingOpen && !newListingDialogUsed) setNewListingDialogUsed(true);
  const [showDisabledListings, setShowDisabledListings] = useState(false);
  // Featured-guitar picker: search text, and the id currently being written.
  const [featuredSearch, setFeaturedSearch] = useState('');
  const [savingFeatured, setSavingFeatured] = useState(false);
  const [featuredError, setFeaturedError] = useState<string | null>(null);
  // The sold/disabled group runs to hundreds of rows after the Reverb backfill, so it gets
  // its own search and paging rather than rendering the whole archive into the accordion.
  const [disabledSearch, setDisabledSearch] = useState('');
  const [disabledPage, setDisabledPage] = useState(1);
  const [selectedListingIds, setSelectedListingIds] = useState<Set<string>>(new Set());
  const [bulkDownloading, setBulkDownloading] = useState(false);
  const [bulkExporting, setBulkExporting] = useState(false);
  const [exportingAll, setExportingAll] = useState(false);
  const [swExportOpen, setSwExportOpen] = useState(false);
  const [ebayExportOpen, setEbayExportOpen] = useState(false);
  // The selected listings in full, fetched when an export dialog is opened.
  const [exportListings, setExportListings] = useState<AdminListing[] | null>(null);
  const [openingExport, setOpeningExport] = useState<'sw' | 'ebay' | null>(null);
  const [initPricesLoading, setInitPricesLoading] = useState(false);
  const lastKnownOrderCountRef = useRef<number | null>(null);
  const initialLoadDoneRef = useRef(false);

  const handleTabChange = (value: string) => setAdminTab('operations', value);

  const fetchListings = async () => {
    setLoadingListings(true);
    try {
      // slim: no descriptions, first photo only. The table shows a title, a price and
      // a thumbnail; the full records for the whole archive are megabytes and took the
      // database many seconds to hand over. Exports fetch what they need in full below.
      const data = await api.authGet<AdminListing[]>('/admin/listings?slim=true');
      setListings(data);
    } catch (err) {
      console.error('Failed to fetch listings:', err);
    } finally {
      setLoadingListings(false);
    }
  };

  const fetchOffers = async () => {
    setLoadingOffers(true);
    try {
      const data = await api.authGet<ConversationOffer[]>('/admin/conversation-offers');
      setConversationOffers(data);
    } catch (err) {
      console.error('Failed to fetch offers:', err);
    } finally {
      setLoadingOffers(false);
    }
  };

  const fetchConversations = async () => {
    setLoadingConversations(true);
    try {
      const data = await api.authGet<Conversation[]>('/messages/conversations');
      setConversations(data);
    } catch (err) {
      console.error('Failed to fetch conversations:', err);
    } finally {
      setLoadingConversations(false);
    }
  };

  const fetchOrders = async () => {
    setLoadingOrders(true);
    try {
      const data = await api.authGet<AdminOrder[]>('/admin/orders');
      setOrders(data);
    } catch (err: unknown) {
      const apiError = err as { status?: number; message?: string };
      console.error('Failed to fetch orders:', apiError.message || 'Unknown error', apiError.status ? `(${apiError.status})` : '');
    } finally {
      setLoadingOrders(false);
    }
  };

  const startEditTracking = (order: AdminOrder) => {
    setEditingTrackingId(order.id);
    setTrackingCarrier(order.trackingCarrier || '');
    setTrackingNumber(order.trackingNumber || '');
  };

  const cancelEditTracking = () => {
    setEditingTrackingId(null);
    setTrackingCarrier('');
    setTrackingNumber('');
  };

  const saveTracking = async (orderId: string) => {
    setSavingTracking(true);
    try {
      await api.authPatch(`/admin/orders/${orderId}/tracking`, {
        trackingCarrier: trackingCarrier || null,
        trackingNumber: trackingNumber || null,
      });
      // Update local state - also set status to "shipped" if tracking is added
      const newStatus = trackingCarrier && trackingNumber ? 'shipped' : undefined;
      setOrders(orders.map(o =>
        o.id === orderId
          ? {
              ...o,
              trackingCarrier: trackingCarrier || null,
              trackingNumber: trackingNumber || null,
              ...(newStatus && { status: newStatus })
            }
          : o
      ));
      cancelEditTracking();
    } catch (err) {
      console.error('Failed to save tracking:', err);
    } finally {
      setSavingTracking(false);
    }
  };

  const cancelOrder = async (orderId: string) => {
    setCancellingOrderId(orderId);
    try {
      await api.authPatch(`/admin/orders/${orderId}/status`, { status: 'cancelled' });
      await fetchOrders();
    } catch (err) {
      console.error('Failed to cancel order:', err);
    } finally {
      setCancellingOrderId(null);
    }
  };

  const restoreOrder = async (orderId: string) => {
    setCancellingOrderId(orderId);
    try {
      await api.authPatch(`/admin/orders/${orderId}/status`, { status: 'completed' });
      await fetchOrders();
    } catch (err) {
      console.error('Failed to restore order:', err);
    } finally {
      setCancellingOrderId(null);
    }
  };

  const copyToClipboard = (text: string) => {
    navigator.clipboard.writeText(text);
  };

  const formatOrderDate = (dateString: string): string => {
    return new Date(dateString).toLocaleDateString('en-US', {
      month: 'short',
      day: 'numeric',
      year: 'numeric',
      hour: 'numeric',
      minute: '2-digit',
    });
  };

  const getStatusDisplay = (status: string): string => {
    switch (status.toLowerCase()) {
      case 'completed':
      case 'paid':
        return 'Payment Received';
      case 'shipped':
        return 'Shipped';
      case 'delivered':
        return 'Delivered';
      case 'cancelled':
        return 'Cancelled';
      default:
        return status;
    }
  };

  const orderColumns: ResponsiveColumn<AdminOrder>[] = [
    {
      id: 'id',
      header: 'Order ID',
      priority: 'primary',
      cell: (order) => (
        <>
          <div className="flex items-center gap-1">
            <Link
              href={`/order/${order.id}`}
              className="font-mono text-xs text-[#6E0114] hover:underline"
              title={order.id}
            >
              {order.id.substring(0, 8)}...
            </Link>
            <button
              onClick={() => copyToClipboard(order.id)}
              className="p-1 text-gray-400 hover:text-gray-600"
              title="Copy full ID"
            >
              <Copy className="h-3 w-3" />
            </button>
          </div>
        </>
      ),
      mobileCell: (order) => (
        <span className="flex items-center gap-1">
          <Link href={`/order/${order.id}`} className="font-mono text-[#6E0114] underline">
            Order {order.id.substring(0, 8)}...
          </Link>
          <CopyButton value={order.id} label="Copy full order ID" />
        </span>
      ),
    },
    {
      id: 'date',
      header: 'Date',
      priority: 'key',
      cell: (order) => (
        <>
          <span className="text-gray-600 text-xs whitespace-nowrap">
            {formatOrderDate(order.createdAt)}
          </span>
        </>
      ),
    },
    {
      id: 'buyer',
      header: 'Buyer',
      priority: 'key',
      wide: true,
      cell: (order) => (
        <>
          <div>
            <p className="font-medium text-[#020E1C] text-sm">{buyerDisplayName(order.buyerName, order)}</p>
            <p className="text-xs text-gray-500">{order.buyerEmail}</p>
            {order.needsDetails && (
              <Link
                href={`/order/${order.id}`}
                className="mt-1 inline-flex items-center gap-1 rounded-full bg-amber-100 px-2 py-0.5 text-xs font-medium text-amber-800 hover:bg-amber-200"
                title="Fill in who bought this"
              >
                <ClipboardList className="h-3 w-3" />
                Needs details
              </Link>
            )}
          </div>
        </>
      ),
      mobileCell: (order) => (
        <div className="min-w-0">
          <p className="font-medium text-[#020E1C] text-sm">{buyerDisplayName(order.buyerName, order)}</p>
          <p className="text-xs text-gray-500 break-all">{order.buyerEmail}</p>
          {order.needsDetails && (
            <Link
              href={`/order/${order.id}`}
              className="mt-1 inline-flex min-h-11 items-center gap-1 rounded-full bg-amber-100 px-3 text-xs font-medium text-amber-800"
            >
              <ClipboardList className="h-3 w-3" />
              Needs details
            </Link>
          )}
        </div>
      ),
    },
    {
      id: 'items',
      header: 'Items',
      priority: 'key',
      wide: true,
      cell: (order) => (
        <>
          <div className="space-y-1">
            {expandedOrderItems === order.id ? (
              <>
                {order.items.map((item, idx) => (
                  <div key={idx} className="text-xs">
                    <span className="text-[#020E1C] break-words">
                      {item.listingTitle}
                    </span>
                    <span className="text-gray-500 ml-1">
                      ({item.quantity}x ${item.price.toLocaleString()})
                    </span>
                  </div>
                ))}
                <button
                  onClick={() => setExpandedOrderItems(null)}
                  className="text-xs text-[#6E0114] hover:underline"
                >
                  Collapse
                </button>
              </>
            ) : (
              <>
                {order.items.map((item, idx) => (
                  <div key={idx} className="text-xs">
                    <span className="text-[#020E1C] line-clamp-1" title={item.listingTitle}>
                      {item.listingTitle.length > 25 ? item.listingTitle.substring(0, 25) + '...' : item.listingTitle}
                    </span>
                    <span className="text-gray-500 ml-1">
                      ({item.quantity}x ${item.price.toLocaleString()})
                    </span>
                  </div>
                ))}
                <button
                  onClick={() => setExpandedOrderItems(order.id)}
                  className="text-xs text-[#6E0114] hover:underline"
                >
                  Expand
                </button>
              </>
            )}
          </div>
        </>
      ),
      // Cards have room for the full titles, so no expand/collapse.
      mobileCell: (order) => (
        <div className="space-y-1">
          {order.items.map((item, idx) => (
            <div key={idx} className="text-xs">
              <span className="text-[#020E1C] break-words">{item.listingTitle}</span>
              <span className="text-gray-500 ml-1">
                ({item.quantity}x ${item.price.toLocaleString()})
              </span>
            </div>
          ))}
        </div>
      ),
    },
    {
      id: 'total',
      header: 'Total',
      priority: 'key',
      cell: (order) => <>
              <span className="font-semibold text-[#020E1C]">
                ${order.totalAmount.toLocaleString()}
              </span>
              <span className="text-gray-500 text-xs ml-1">{order.currency}</span>
            </>,
    },
    {
      id: 'payment',
      header: 'Payment',
      priority: 'badge',
      cell: (order) => (
        <>
          <span className={`inline-flex items-center whitespace-nowrap px-2 py-1 rounded-full text-xs font-medium ${
            isInPersonOrder(order)
              ? 'bg-[#6E0114]/10 text-[#6E0114]'
              : order.paymentMethod === 'stripe'
              ? 'bg-purple-100 text-purple-700'
              : 'bg-blue-100 text-blue-700'
          }`}>
            {paymentLabel(order)}
          </span>
        </>
      ),
    },
    {
      id: 'status',
      header: 'Status',
      priority: 'badge',
      cell: (order) => (
        <>
          <span className={`inline-flex items-center px-2 py-1 rounded-full text-xs font-medium ${
            order.status === 'cancelled'
              ? 'bg-red-100 text-red-700'
              : order.status === 'pending'
              ? 'bg-yellow-100 text-yellow-700'
              : 'bg-green-100 text-green-700'
          }`}>
            {getStatusDisplay(order.status)}
          </span>
        </>
      ),
    },
    {
      id: 'tracking',
      header: 'Tracking',
      priority: 'key',
      wide: true,
      cell: (order) => (
        <>
          {editingTrackingId === order.id ? (
            <div className="space-y-2">
              <select
                value={trackingCarrier}
                onChange={(e) => setTrackingCarrier(e.target.value)}
                className="w-full text-xs border border-gray-300 rounded px-2 py-1"
              >
                <option value="">Select carrier...</option>
                <option value="UPS">UPS</option>
                <option value="USPS">USPS</option>
                <option value="FedEx">FedEx</option>
              </select>
              <input
                type="text"
                value={trackingNumber}
                onChange={(e) => setTrackingNumber(e.target.value)}
                placeholder="Tracking number"
                className="w-full text-xs border border-gray-300 rounded px-2 py-1"
              />
              <div className="flex gap-1">
                <Button
                  size="sm"
                  onClick={() => saveTracking(order.id)}
                  disabled={savingTracking}
                  className="text-xs h-6 px-2 bg-[#6E0114] hover:bg-[#580110] text-[#FFFFF3]"
                >
                  {savingTracking ? 'Saving...' : 'Save'}
                </Button>
                <Button
                  size="sm"
                  variant="outline"
                  onClick={cancelEditTracking}
                  disabled={savingTracking}
                  className="text-xs h-6 px-2"
                >
                  Cancel
                </Button>
              </div>
            </div>
          ) : order.trackingCarrier && order.trackingNumber ? (
            <div className="space-y-1">
              <p className="text-xs font-medium text-[#020E1C]">{order.trackingCarrier}</p>
              <p className="text-xs text-gray-600 font-mono">{order.trackingNumber}</p>
              <button
                onClick={() => startEditTracking(order)}
                className="text-xs text-[#6E0114] hover:underline"
              >
                Edit
              </button>
            </div>
          ) : isHandedOver(order) ? (
            <span className="text-xs text-gray-500">Handed over in person</span>
          ) : (
            <button
              onClick={() => startEditTracking(order)}
              className="text-xs text-[#6E0114] hover:underline"
            >
              Add tracking
            </button>
          )}
        </>
      ),
    },
    {
      id: 'address',
      header: 'Address',
      priority: 'detail',
      wide: true,
      cell: (order) => (
        <>
          {isHandedOver(order) && !order.shippingAddress.line1 ? (
            <span className="text-xs text-gray-500">None (in person)</span>
          ) : (
          <>
          <button
            onClick={() => setExpandedOrderId(expandedOrderId === order.id ? null : order.id)}
            className="flex items-center gap-1 text-xs text-gray-600 hover:text-[#020E1C]"
          >
            {expandedOrderId === order.id ? (
              <>
                <ChevronUp className="h-3 w-3" />
                Hide
              </>
            ) : (
              <>
                <ChevronDown className="h-3 w-3" />
                View
              </>
            )}
          </button>
          {expandedOrderId === order.id && (
            <div className="mt-2 p-2 bg-gray-50 rounded text-xs">
              <p className="font-medium">{order.shippingAddress.fullName}</p>
              <p>{order.shippingAddress.line1}</p>
              {order.shippingAddress.line2 && <p>{order.shippingAddress.line2}</p>}
              <p>
                {order.shippingAddress.city}, {order.shippingAddress.state} {order.shippingAddress.postalCode}
              </p>
              <p>{order.shippingAddress.country}</p>
            </div>
          )}
          </>
          )}
        </>
      ),
      // Already behind the card's Details expander, so show it outright.
      mobileCell: (order) =>
        isHandedOver(order) && !order.shippingAddress.line1 ? (
          <span className="text-xs text-gray-500">None (in person)</span>
        ) : (
          <div className="text-xs">
            <p className="font-medium">{order.shippingAddress.fullName}</p>
            <p>{order.shippingAddress.line1}</p>
            {order.shippingAddress.line2 && <p>{order.shippingAddress.line2}</p>}
            <p>
              {order.shippingAddress.city}, {order.shippingAddress.state} {order.shippingAddress.postalCode}
            </p>
            <p>{order.shippingAddress.country}</p>
          </div>
        ),
    },
    {
      id: 'actions',
      header: 'Actions',
      priority: 'actions',
      cell: (order) => (
        <>
          {order.status === 'cancelled' ? (
            <button
              onClick={() => restoreOrder(order.id)}
              disabled={cancellingOrderId === order.id}
              className="text-xs text-green-700 hover:underline disabled:opacity-50"
            >
              {cancellingOrderId === order.id ? 'Restoring...' : 'Restore'}
            </button>
          ) : (
            <button
              onClick={() => cancelOrder(order.id)}
              disabled={cancellingOrderId === order.id}
              className="text-xs text-red-600 hover:underline disabled:opacity-50"
            >
              {cancellingOrderId === order.id ? 'Cancelling...' : 'Cancel'}
            </button>
          )}
        </>
      ),
    },
  ];


  const startReply = (conversationId: string) => {
    setReplyingToId(conversationId);
    setReplyText('');
    setTimeout(() => replyInputRef.current?.focus(), 100);
  };

  const cancelReply = () => {
    setReplyingToId(null);
    setReplyText('');
  };

  const sendReply = async (conversation: Conversation) => {
    if (!replyText.trim() || sendingReply || !conversation.otherUserId) return;

    setSendingReply(true);
    try {
      await api.authPost('/messages', {
        recipientId: conversation.otherUserId,
        messageText: replyText.trim(),
        listingId: conversation.listingId,
      });

      // Update the conversation's last message in the list
      setConversations(prev => prev.map(c =>
        c.id === conversation.id
          ? { ...c, lastMessage: replyText.trim(), lastMessageAt: new Date().toISOString() }
          : c
      ));

      setReplyingToId(null);
      setReplyText('');
    } catch (err) {
      console.error('Failed to send reply:', err);
    } finally {
      setSendingReply(false);
    }
  };

  const filteredOrders = filterOrders(orders, orderFilters);

  const filteredConversationOffers = conversationOffers.filter(offer => {
    if (offerStatusFilter !== 'all' && offer.offerStatus !== offerStatusFilter) {
      return false;
    }
    return true;
  });

  // The public pages are cached, so anything that changes a guitar has to drop the pages
  // showing it, or they keep the old price or a guitar that is no longer there.
  const refreshPublicPages = async (listingId?: string) => {
    try {
      await fetch('/api/revalidate-sold', {
        method: 'POST',
        headers: { ...getAuthHeaders(), 'Content-Type': 'application/json' },
        body: JSON.stringify({ listingId }),
      });
    } catch (err) {
      console.error('Failed to refresh the public pages:', err);
    }
  };

  /**
   * Feature one guitar on the homepage. The server clears the previous pick, so the
   * local state is updated the same way rather than trusting two flags to agree.
   */
  const setFeatured = async (id: string) => {
    setSavingFeatured(true);
    setFeaturedError(null);
    try {
      await api.authPut<{ id: string; featured: boolean }>(`/admin/listings/${id}/featured`);
      setListings(prev => prev.map(l => ({ ...l, featured: l.id === id })));
      setFeaturedSearch('');
      await refreshPublicPages();
    } catch (err) {
      setFeaturedError(
        err instanceof Error ? err.message : 'Could not feature that guitar.'
      );
    } finally {
      setSavingFeatured(false);
    }
  };

  const clearFeatured = async () => {
    setSavingFeatured(true);
    setFeaturedError(null);
    try {
      await api.authDelete<{ featured: string | null }>('/admin/listings/featured');
      setListings(prev => prev.map(l => ({ ...l, featured: false })));
      await refreshPublicPages();
    } catch (err) {
      setFeaturedError(
        err instanceof Error ? err.message : 'Could not clear the featured guitar.'
      );
    } finally {
      setSavingFeatured(false);
    }
  };

  // Jump straight to this guitar's transaction in Finances.
  const openListingFinances = async (id: string) => {
    setOpeningFinancesId(id);
    try {
      const txn = await api.authGet<{ id: string }>(`/admin/transactions/by-listing/${id}`);
      router.push(`/finances?txn=${txn.id}`);
    } catch {
      showToast('No finance transaction found for this listing', 'info');
      setOpeningFinancesId(null);
    }
  };

  const toggleListing = async (id: string) => {
    // Disabling: open each marketplace's listings page so it can be taken down
    // there too. Must run before any await, or the browser blocks the tabs.
    // On phones the pages are offered as links in the dialog below instead.
    const onPhone = isPhoneOrTablet();
    if (!onPhone && listings.find(l => l.id === id)?.disabled === false) {
      for (const { url } of MARKETPLACE_LISTINGS_PAGES) window.open(url, '_blank', 'noopener');
    }
    setTogglingId(id);
    try {
      const response = await api.authPatch<{ id: string; disabled: boolean }>(`/admin/listings/${id}/toggle-disabled`);
      setListings(prev =>
        prev.map(l => (l.id === id ? { ...l, disabled: response.disabled } : l))
      );
      await refreshPublicPages(id);
      // Only when deactivating (active -> disabled), offer to edit the linked transaction.
      if (response.disabled) {
        let transactionId: string | null = null;
        try {
          const txn = await api.authGet<{ id: string }>(`/admin/transactions/by-listing/${id}`);
          transactionId = txn.id;
        } catch {
          showToast('No finance transaction found for this listing', 'info');
        }
        if (transactionId || onPhone) {
          setDeactivatePrompt({ transactionId, showMarketplaceLinks: onPhone });
        }
      }
    } catch (err) {
      console.error('Failed to toggle listing:', err);
    } finally {
      setTogglingId(null);
    }
  };

  /**
   * Reflects a newly created reservation onto the listings table without a refetch.
   */
  const handleReservationCreated = (reservation: {
    id: string;
    listing_id: string;
    type: string;
    type_label: string;
    status: string;
    user_name: string | null;
    is_unassigned: boolean;
  }) => {
    void refreshPublicPages(reservation.listing_id);
    setListings(prev =>
      prev.map(l =>
        l.id === reservation.listing_id
          ? {
              ...l,
              is_reserved: true,
              reservation_id: reservation.id,
              reservation_type: reservation.type,
              reservation_type_label: reservation.type_label,
              reservation_status: reservation.status,
              reservation_user_name: reservation.user_name,
              reservation_unassigned: reservation.is_unassigned,
            }
          : l
      )
    );
  };

  const deleteListing = async (listing: AdminListing) => {
    if (!confirm(`Are you sure you want to permanently delete "${listing.listing_title}"? This cannot be undone.`)) {
      return;
    }

    setDeletingId(listing.id);
    try {
      await api.authDelete(`/admin/listings/${listing.id}`);
      setListings(prev => prev.filter(l => l.id !== listing.id));
      await refreshPublicPages(listing.id);
    } catch (err) {
      console.error('Failed to delete listing:', err);
      alert('Failed to delete listing');
    } finally {
      setDeletingId(null);
    }
  };

  // Bulk selection helpers
  const toggleSelectListing = (id: string) => {
    setSelectedListingIds(prev => {
      const next = new Set(prev);
      if (next.has(id)) next.delete(id); else next.add(id);
      return next;
    });
  };

  const toggleSelectAll = (listingIds: string[]) => {
    const allSelected = listingIds.every(id => selectedListingIds.has(id));
    if (allSelected) {
      setSelectedListingIds(prev => {
        const next = new Set(prev);
        listingIds.forEach(id => next.delete(id));
        return next;
      });
    } else {
      setSelectedListingIds(prev => {
        const next = new Set(prev);
        listingIds.forEach(id => next.add(id));
        return next;
      });
    }
  };

  /**
   * The selected listings with their descriptions and every photo. The list on screen
   * is the slim version, so anything that exports asks for the full records first, in
   * the order they appear in the table.
   */
  const loadFullSelected = async (): Promise<AdminListing[]> => {
    const ids = listings.filter(l => selectedListingIds.has(l.id)).map(l => l.id);
    if (ids.length === 0) return [];
    const batches: string[][] = [];
    for (let i = 0; i < ids.length; i += FULL_LISTING_BATCH) {
      batches.push(ids.slice(i, i + FULL_LISTING_BATCH));
    }
    const pages = await Promise.all(
      batches.map(batch => api.authGet<AdminListing[]>(`/admin/listings?ids=${batch.join(',')}`)),
    );
    const byId = new Map(pages.flat().map(l => [l.id, l]));
    return ids.map(id => byId.get(id)).filter((l): l is AdminListing => !!l);
  };

  const openExportModal = async (which: 'sw' | 'ebay') => {
    setOpeningExport(which);
    try {
      const full = await loadFullSelected();
      if (full.length === 0) return;
      setExportListings(full);
      if (which === 'sw') setSwExportOpen(true);
      else setEbayExportOpen(true);
    } catch (err) {
      console.error('Failed to load listings for export:', err);
      showToast('Could not load the selected listings', 'error');
    } finally {
      setOpeningExport(null);
    }
  };

  const handleBulkFbExport = async () => {
    setBulkExporting(true);
    try {
      await exportFbWorkbook(await loadFullSelected());
    } catch (err) {
      console.error('FB export failed:', err);
      showToast('FB export failed', 'error');
    } finally {
      setBulkExporting(false);
    }
  };

  const exportFbWorkbook = async (selected: AdminListing[]) => {
    if (selected.length === 0) return;
    const XLSX = await import('xlsx');

    const boilerplate = "Located in Columbus, Ohio. Will ship via UPS. Local pickup is even better. I'll take all forms of payment - cash, zelle, venmo, credit card, cash app, etc. Hearing out offers for local trades as well. Guitar is also listed on our site lukesguitarshop.com . Let me know if you have any questions. Thanks for looking!";

    const wb = XLSX.utils.book_new();
    const templateData: (string | number)[][] = [
      ['Facebook Marketplace Bulk Upload Template'],
      ['You can create up to 50 listings at once. When you are finished, be sure to save or export this as an XLS/XLSX file.'],
      ['REQUIRED | Plain text (up to 150 characters', 'REQUIRED | A whole number in $', 'REQUIRED | Supported values: "New"; "Used - Like New"; "Used - Good"; "Used - Fair"', 'OPTIONAL | Plain text (up to 5000 characters)', 'OPTIONAL | Type of listing'],
      ['TITLE', 'PRICE', 'CONDITION', 'DESCRIPTION', 'CATEGORY'],
    ];

    for (const listing of selected) {
      const description = htmlToPlainText(listing.description || '') + '\n\n\n' + boilerplate;
      templateData.push([
        (listing.listing_title || '').slice(0, 150),
        Math.round(listing.price),
        'Used - Like New',
        description,
        'Musical Instruments//Guitars & Basses//Electric Guitars',
      ]);
    }

    const ws = XLSX.utils.aoa_to_sheet(templateData);
    ws['!cols'] = [{ wch: 50 }, { wch: 10 }, { wch: 20 }, { wch: 80 }, { wch: 50 }];
    XLSX.utils.book_append_sheet(wb, ws, 'Bulk Upload Template');

    const vsWs = XLSX.utils.aoa_to_sheet([[]]);
    XLSX.utils.book_append_sheet(wb, vsWs, 'VALIDATION');

    XLSX.writeFile(wb, `fb_bulk_upload_${selected.length}_listings.xlsx`);
  };

  const handleBulkPhotoDownload = async (preloaded?: AdminListing[]) => {
    setBulkDownloading(true);

    try {
      const selected = preloaded ?? (await loadFullSelected());
      if (selected.length === 0) return;
      const { default: JSZip } = await import('jszip');
      const zip = new JSZip();

      for (const listing of selected) {
        if (!listing.images || listing.images.length === 0) continue;

        const folderName = listing.listing_title
          .replace(/[^a-zA-Z0-9\s-]/g, '')
          .replace(/\s+/g, ' ')
          .trim()
          .substring(0, 100);

        const folder = zip.folder(folderName)!;

        const fetchPromises = listing.images.map(async (imageUrl, index) => {
          try {
            const response = await fetch(getFullQualityUrl(imageUrl));
            const blob = await response.blob();
            const urlParts = imageUrl.split('.');
            const ext = urlParts[urlParts.length - 1].split('?')[0].toLowerCase();
            const extension = ['jpg', 'jpeg', 'png', 'gif', 'webp'].includes(ext) ? ext : 'jpg';
            folder.file(`${index + 1}.${extension}`, blob);
          } catch (err) {
            console.error(`Failed to fetch image ${index + 1} for ${listing.listing_title}:`, err);
          }
        });

        await Promise.all(fetchPromises);
      }

      const zipBlob = await zip.generateAsync({ type: 'blob' });
      const url = URL.createObjectURL(zipBlob);
      const a = document.createElement('a');
      a.href = url;
      a.download = `photos_${selected.length}_listings.zip`;
      document.body.appendChild(a);
      a.click();
      document.body.removeChild(a);
      URL.revokeObjectURL(url);
    } catch (err) {
      console.error('Failed to create bulk photo zip:', err);
    } finally {
      setBulkDownloading(false);
    }
  };

  const downloadCsv = (csv: string, filename: string) => {
    const url = URL.createObjectURL(new Blob([csv], { type: 'text/csv;charset=utf-8;' }));
    const a = document.createElement('a');
    a.href = url;
    a.download = filename;
    document.body.appendChild(a);
    a.click();
    document.body.removeChild(a);
    URL.revokeObjectURL(url);
  };

  // One click for the whole batch: FB, Sweetwater and eBay files with the same
  // defaults their review modals start from (no review step), then the photos.
  // The single buttons stay for when something needs adjusting first.
  const handleExportAll = async () => {
    if (!listings.some(l => selectedListingIds.has(l.id))) return;
    // Open the upload pages first, while still inside the click -- browsers
    // block window.open once an await has run.
    for (const url of BULK_UPLOAD_PAGES) window.open(url, '_blank', 'noopener');
    setExportingAll(true);
    try {
      const [selected, { buildBulkUploadCsv }, { deriveRow }, { LISTING_DEFAULTS, buildListingCsv, deriveListingRow }] =
        await Promise.all([
          loadFullSelected(),
          import('@/lib/sweetwater/bulk-upload'),
          import('@/lib/sweetwater/derive'),
          import('@/lib/ebay/listing'),
        ]);
      if (selected.length === 0) return;
      await exportFbWorkbook(selected);
      downloadCsv(
        buildBulkUploadCsv(selected.map(deriveRow)),
        `sweetwater_bulk_upload_${selected.length}_listings.csv`,
      );
      downloadCsv(
        buildListingCsv(selected.map(deriveListingRow), {
          action: LISTING_DEFAULTS.action,
          shippingService: LISTING_DEFAULTS.shippingService,
        }),
        `ebay_${LISTING_DEFAULTS.action.toLowerCase()}_listings_${selected.length}.csv`,
      );
      await handleBulkPhotoDownload(selected);
    } catch (err) {
      console.error('Export all failed:', err);
      showToast('Export all failed partway -- check your downloads', 'error');
    } finally {
      setExportingAll(false);
    }
  };

  const startEditPrice = (listing: AdminListing) => {
    setEditingPriceId(listing.id);
    setEditPriceValue(listing.price.toString());
  };

  const cancelEditPrice = () => {
    setEditingPriceId(null);
    setEditPriceValue('');
  };

  const savePrice = async (id: string) => {
    const price = parseFloat(editPriceValue);
    if (isNaN(price) || price <= 0) {
      return;
    }

    setSavingPriceId(id);
    try {
      const response = await api.authPatch<{ id: string; price: number }>(`/admin/listings/${id}/price`, { price });
      setListings(prev =>
        prev.map(l => (l.id === id ? { ...l, price: response.price } : l))
      );
      setEditingPriceId(null);
      setEditPriceValue('');
      await refreshPublicPages(id);
    } catch (err) {
      console.error('Failed to update price:', err);
    } finally {
      setSavingPriceId(null);
    }
  };

  useEffect(() => {
    if (isAdmin) {
      fetchListings();
      fetchOffers();
      fetchConversations();
      fetchOrders();
    }
  }, [isAdmin]);

  // Poll for new orders and show toast notification
  const checkForNewOrders = useCallback(async () => {
    if (!isAdmin) return;

    try {
      // Runs every 30 seconds, so it asks only how many orders there are and fetches
      // the list itself when that number has gone up.
      const { count: newOrderCount } = await api.authGet<{ count: number }>('/admin/orders/count');

      // Only show toast if this isn't the initial load and there are new orders
      if (initialLoadDoneRef.current && lastKnownOrderCountRef.current !== null) {
        const newOrdersAdded = newOrderCount - lastKnownOrderCountRef.current;
        if (newOrdersAdded > 0) {
          const message = newOrdersAdded === 1
            ? 'New order received!'
            : `${newOrdersAdded} new orders received!`;
          showToast(message, 'success', 8000);
          setOrders(await api.authGet<AdminOrder[]>('/admin/orders'));
        }
      } else {
        initialLoadDoneRef.current = true;
      }

      lastKnownOrderCountRef.current = newOrderCount;
    } catch (err) {
      console.error('Failed to check for new orders:', err);
    }
  }, [isAdmin, showToast, setOrders]);

  // Set initial order count when orders are first loaded
  useEffect(() => {
    if (orders.length > 0 && lastKnownOrderCountRef.current === null) {
      lastKnownOrderCountRef.current = orders.length;
      initialLoadDoneRef.current = true;
    }
  }, [orders.length]);

  // Poll for new orders every 30 seconds
  useEffect(() => {
    if (!isAdmin) return;

    const interval = setInterval(checkForNewOrders, 30000);
    return () => clearInterval(interval);
  }, [isAdmin, checkForNewOrders]);

  const runScraper = async () => {
    setLoading(true);
    setResult(null);

    try {
      const response = await api.authPost<ScraperResponse>('/admin/run-scraper', {});
      setResult(response);
      // The scraper disables anything no longer live on Reverb, which moves it into /sold.
      await refreshPublicPages();
    } catch (err) {
      setResult({
        success: false,
        message: 'Failed to run scraper',
        error: err instanceof Error ? err.message : 'Unknown error',
      });
    } finally {
      setLoading(false);
    }
  };

  const initializeOriginalPrices = async () => {
    setInitPricesLoading(true);
    try {
      const response = await api.authPost<{ success: boolean; message: string; updatedCount: number }>('/admin/initialize-original-prices', {});
      alert(response.message);
    } catch (err) {
      alert('Failed to initialize prices: ' + (err instanceof Error ? err.message : 'Unknown error'));
    } finally {
      setInitPricesLoading(false);
    }
  };

  if (isLoading) {
    return (
      <div className="flex justify-center items-center min-h-[400px]">
        <Loader2 className="h-8 w-8 animate-spin text-gray-400" />
      </div>
    );
  }

  if (!isAdmin) {
    return (
      <div className="max-w-md mx-auto mt-16">
        <div className="bg-[#FFFFF3] rounded-lg border border-gray-200 p-8">
          <div className="flex items-center justify-center mb-6">
            <div className="bg-red-100 p-3 rounded-full">
              <ShieldX className="h-8 w-8 text-red-600" />
            </div>
          </div>
          <h1 className="text-2xl font-bold text-[#020E1C] text-center mb-2">Access Denied</h1>
          <p className="text-gray-600 text-center mb-6">
            {isAuthenticated
              ? "You don't have permission to access the admin portal."
              : "Please sign in with an admin account to access this page."
            }
          </p>

          <div className="space-y-3">
            {!isAuthenticated && (
              <Button
                onClick={() => setShowLoginModal(true)}
                className="w-full bg-[#6E0114] hover:bg-[#580110] text-[#FFFFF3] font-semibold py-3"
              >
                Sign In
              </Button>
            )}
            <Link href="/" className="block">
              <Button
                variant="outline"
                className="w-full py-3"
              >
                <ArrowLeft className="h-4 w-4 mr-2" />
                Back to Home
              </Button>
            </Link>
          </div>
        </div>
      </div>
    );
  }

  return (
    <div className="max-w-4xl lg:max-w-6xl xl:max-w-7xl mx-auto">
      <Tabs value={activeTab} onValueChange={handleTabChange} className="w-full">
        {/* Manage Listings Tab */}
        <TabsContent value="listings">
          <div className="bg-[#FFFFF3] rounded-lg border border-gray-200 p-6">
            <div className="flex flex-wrap items-center justify-between gap-3 mb-4">
              <div className="min-w-0">
                <h2 className="text-xl font-semibold text-[#020E1C]">Manage Listings</h2>
                <p className="text-gray-600 text-sm mt-1">Enable or disable listings manually</p>
                {listings.length > 0 && (
                  <p className="text-sm mt-2 text-[#020E1C]">
                    <span className="text-2xl font-semibold tabular-nums">{listings.filter(l => !l.disabled).length}</span>{' '}
                    {listings.filter(l => !l.disabled).length === 1 ? 'guitar' : 'guitars'} live
                  </p>
                )}
              </div>
              <div className="flex items-center gap-2">
                <Button onClick={() => setNewListingOpen(true)} className="text-sm">
                  <Plus className="h-4 w-4 mr-1.5" />
                  New listing
                </Button>
                <Button
                  onClick={fetchListings}
                  disabled={loadingListings}
                  variant="outline"
                  className="text-sm"
                >
                  {loadingListings ? <Loader2 className="h-4 w-4 animate-spin" /> : 'Refresh'}
                </Button>
              </div>
            </div>
            {loadingListings && listings.length === 0 ? (
              <div className="flex justify-center py-8">
                <Loader2 className="h-8 w-8 animate-spin text-gray-400" />
              </div>
            ) : listings.length === 0 ? (
              <p className="text-gray-500 text-center py-8">No listings found</p>
            ) : (() => {
              const activeListings = listings.filter(l => !l.disabled);
              const disabledListings = listings.filter(l => l.disabled);

              const DISABLED_PER_PAGE = 25;
              const disabledQuery = disabledSearch.trim().toLowerCase();
              const filteredDisabled = disabledQuery
                ? disabledListings.filter(l =>
                    l.listing_title?.toLowerCase().includes(disabledQuery))
                : disabledListings;
              const disabledTotalPages = Math.max(
                1, Math.ceil(filteredDisabled.length / DISABLED_PER_PAGE));
              // A search can strand the reader past the end of a shorter result set.
              const disabledCurrentPage = Math.min(disabledPage, disabledTotalPages);
              const disabledStart = (disabledCurrentPage - 1) * DISABLED_PER_PAGE;
              const pagedDisabled = filteredDisabled.slice(
                disabledStart, disabledStart + DISABLED_PER_PAGE);

              // Select-all covers the rows the table was given (one page of the
              // disabled list, not the hundreds hidden on other pages).
              const listingColumns = (listingIds: string[]): ResponsiveColumn<AdminListing>[] => [
                {
                  id: 'select',
                  header: (
                    <input
                      type="checkbox"
                      checked={listingIds.length > 0 && listingIds.every(id => selectedListingIds.has(id))}
                      onChange={() => toggleSelectAll(listingIds)}
                      className="h-4 w-4 rounded border-gray-300 text-[#6E0114] focus:ring-[#6E0114] cursor-pointer"
                      aria-label="Select all"
                    />
                  ),
                  priority: 'actions',
                  headerClassName: 'w-8',
                  cellClassName: 'w-8',
                  cell: (listing) => (
                    <>
                      <input
                        type="checkbox"
                        checked={selectedListingIds.has(listing.id)}
                        onChange={() => toggleSelectListing(listing.id)}
                        className="h-4 w-4 rounded border-gray-300 text-[#6E0114] focus:ring-[#6E0114] cursor-pointer"
                      />
                    </>
                  ),
                  mobileCell: (listing) => (
                    <label className="flex min-h-11 w-full cursor-pointer items-center gap-2 text-sm text-gray-700">
                      <input
                        type="checkbox"
                        checked={selectedListingIds.has(listing.id)}
                        onChange={() => toggleSelectListing(listing.id)}
                        className="h-5 w-5 rounded border-gray-300 text-[#6E0114] focus:ring-[#6E0114]"
                      />
                      Select for export
                    </label>
                  ),
                },
                {
                  id: 'image',
                  header: 'Image',
                  priority: 'desktop',
                  cell: (listing) => (
                    <>
                      {listing.images?.[0] ? (
                        <Image
                          src={listing.images[0]}
                          alt={listing.listing_title}
                          width={48}
                          height={48}
                          className="rounded object-cover"
                        />
                      ) : (
                        <div className="w-12 h-12 bg-gray-200 rounded" />
                      )}
                    </>
                  ),
                },
                {
                  id: 'title',
                  header: 'Title',
                  priority: 'primary',
                  cell: (listing) => (
                    <>
                      <span className="flex min-w-0 flex-col items-start gap-1">
                        <span className="font-medium text-[#020E1C] line-clamp-2">{listing.listing_title}</span>
                        {listing.seller_name && (
                          <span className="inline-flex items-center px-2 py-0.5 rounded text-xs font-medium bg-blue-100 text-blue-800">
                            Seller: {listing.seller_name}
                          </span>
                        )}
                      </span>
                    </>
                  ),
                  mobileCell: (listing) =>
                    listing.seller_name
                      ? `${listing.listing_title} (Seller: ${listing.seller_name})`
                      : listing.listing_title,
                },
                {
                  id: 'condition',
                  header: 'Condition',
                  priority: 'key',
                  cellClassName: 'text-gray-600',
                  isEmpty: (listing) => !listing.condition,
                  emptyLabel: 'Not set',
                  cell: (listing) => listing.condition || '-',
                },
                {
                  id: 'price',
                  header: 'Price',
                  priority: 'key',
                  cell: (listing) => (
                    <>
                      {editingPriceId === listing.id ? (
                        <div className="flex items-center gap-1">
                          <span className="text-[#020E1C]">$</span>
                          <input
                            type="number"
                            value={editPriceValue}
                            onChange={(e) => setEditPriceValue(e.target.value)}
                            className="w-24 px-2 py-1 border border-gray-300 rounded text-sm focus:ring-2 focus:ring-[#6E0114] focus:border-transparent outline-none"
                            min="0.01"
                            step="0.01"
                            autoFocus
                            onKeyDown={(e) => {
                              if (e.key === 'Enter') savePrice(listing.id);
                              if (e.key === 'Escape') cancelEditPrice();
                            }}
                          />
                          <button
                            onClick={() => savePrice(listing.id)}
                            disabled={savingPriceId === listing.id}
                            className="p-1 text-green-600 hover:text-green-700 disabled:opacity-50"
                            title="Save"
                          >
                            {savingPriceId === listing.id ? (
                              <Loader2 className="h-4 w-4 animate-spin" />
                            ) : (
                              <Check className="h-4 w-4" />
                            )}
                          </button>
                          <button
                            onClick={cancelEditPrice}
                            className="p-1 text-gray-500 hover:text-gray-700"
                            title="Cancel"
                          >
                            <X className="h-4 w-4" />
                          </button>
                        </div>
                      ) : (
                        <div className="flex items-center gap-2">
                          <span className="text-[#020E1C] font-medium">${listing.price.toLocaleString()}</span>
                          <button
                            onClick={() => startEditPrice(listing)}
                            className="p-1 text-gray-400 hover:text-gray-600"
                            title="Edit price"
                          >
                            <Pencil className="h-3.5 w-3.5" />
                          </button>
                        </div>
                      )}
                    </>
                  ),
                },
                {
                  id: 'views',
                  header: 'Views',
                  priority: 'key',
                  cellClassName: 'text-gray-600 tabular-nums',
                  cell: (listing) => (listing.view_count ?? 0).toLocaleString(),
                },
                {
                  id: 'watchers',
                  header: 'Watchers',
                  priority: 'key',
                  cellClassName: 'text-gray-600 tabular-nums',
                  cell: (listing) => (listing.watcher_count ?? 0).toLocaleString(),
                },
                {
                  id: 'status',
                  header: 'Status',
                  priority: 'badge',
                  cell: (listing) => (
                    <>
                      {listing.disabled ? (
                        <span className="inline-flex items-center px-2 py-1 rounded-full text-xs font-medium bg-red-100 text-red-700">
                          Disabled
                        </span>
                      ) : listing.is_reserved ? (
                        // Type + who it's held for, at a glance.
                        <div className="flex flex-col gap-0.5">
                          <span className="inline-flex w-fit items-center px-2 py-1 rounded-full text-xs font-medium bg-yellow-100 text-yellow-800">
                            {listing.reservation_type_label || 'On Hold'}
                          </span>
                          <span className="text-xs text-gray-500">
                            {listing.reservation_unassigned
                              ? 'Unassigned'
                              : listing.reservation_user_name || '—'}
                          </span>
                        </div>
                      ) : (
                        <span className="inline-flex items-center px-2 py-1 rounded-full text-xs font-medium bg-green-100 text-green-700">
                          Active
                        </span>
                      )}
                    </>
                  ),
                },
                {
                  id: 'actions',
                  header: 'Action',
                  priority: 'actions',
                  cell: (listing) => (
                    <>
                      <div className="flex items-center gap-2 max-md:w-full max-md:flex-wrap">
                        <a
                          href={`/listing/${listing.id}`}
                          target="_blank"
                          rel="noopener noreferrer"
                          className="inline-flex items-center gap-1 px-2 py-1.5 rounded text-xs font-medium text-gray-600 hover:text-[#020E1C] hover:bg-gray-100 transition-colors"
                        >
                          <ExternalLink className="h-3 w-3" />
                          View
                        </a>
                        <button
                          onClick={() => openListingFinances(listing.id)}
                          disabled={openingFinancesId === listing.id}
                          className="inline-flex items-center gap-1 px-2 py-1.5 rounded text-xs font-medium text-gray-600 hover:text-[#020E1C] hover:bg-gray-100 transition-colors disabled:opacity-50"
                          title="Open this guitar's transaction in Finances"
                        >
                          {openingFinancesId === listing.id ? (
                            <Loader2 className="h-3 w-3 animate-spin" />
                          ) : (
                            <DollarSign className="h-3 w-3" />
                          )}
                          Finances
                        </button>
                        {/* The old "Pending for Trade-In" toggle is gone. Reservations
                            carry a customer, terms and an expiry, so they're created
                            through a dialog and managed on the Reservations tab. */}
                        {listing.is_reserved ? (
                          <Link
                            href="/admin/other-tools?tab=reservations"
                            className="inline-flex items-center gap-1 px-3 py-1.5 rounded text-xs font-medium bg-yellow-500 hover:bg-yellow-600 text-white transition-colors"
                            title="Manage this reservation"
                          >
                            <Bookmark className="h-3 w-3" />
                            Reserved
                          </Link>
                        ) : (
                          <button
                            onClick={() =>
                              setReservingListing({
                                id: listing.id,
                                title: listing.listing_title,
                                price: listing.price,
                              })
                            }
                            disabled={listing.disabled}
                            className="inline-flex items-center gap-1 px-3 py-1.5 rounded text-xs font-medium bg-yellow-100 hover:bg-yellow-200 text-yellow-800 transition-colors disabled:opacity-50"
                            title="Mark as pending"
                          >
                            <Bookmark className="h-3 w-3" />
                            Mark pending
                          </button>
                        )}
                        <button
                          onClick={() => toggleListing(listing.id)}
                          disabled={togglingId === listing.id}
                          className={`inline-flex items-center gap-1 px-3 py-1.5 rounded text-xs font-medium transition-colors ${
                            listing.disabled
                              ? 'bg-green-600 hover:bg-green-700 text-[#FFFFF3]'
                              : 'bg-gray-600 hover:bg-gray-700 text-[#FFFFF3]'
                          } disabled:opacity-50`}
                        >
                          {togglingId === listing.id ? (
                            <Loader2 className="h-3 w-3 animate-spin" />
                          ) : listing.disabled ? (
                            <>
                              <ToggleRight className="h-3 w-3" />
                              Enable
                            </>
                          ) : (
                            <>
                              <ToggleLeft className="h-3 w-3" />
                              Disable
                            </>
                          )}
                        </button>
                        <button
                          onClick={() => deleteListing(listing)}
                          disabled={deletingId === listing.id}
                          className="inline-flex items-center gap-1 px-2 py-1.5 rounded text-xs font-medium text-red-600 hover:text-[#FFFFF3] hover:bg-red-600 transition-colors disabled:opacity-50"
                          title="Delete listing"
                        >
                          {deletingId === listing.id ? (
                            <Loader2 className="h-3 w-3 animate-spin" />
                          ) : (
                            <Trash2 className="h-3 w-3" />
                          )}
                        </button>
                      </div>
                    </>
                  ),
                },
              ];

              const renderListingTable = (rows: AdminListing[], label: string) => (
                <ResponsiveTable
                  label={label}
                  columns={listingColumns(rows.map(l => l.id))}
                  rows={rows}
                  mobileMedia={(listing) =>
                    listing.images?.[0] ? (
                      <Image
                        src={listing.images[0]}
                        alt=""
                        width={72}
                        height={72}
                        className="h-[72px] w-[72px] object-cover"
                      />
                    ) : (
                      <div className="h-[72px] w-[72px] bg-gray-200" />
                    )
                  }
                  rowKey={(listing) => listing.id}
                  rowClassName={(listing) => `border-b border-gray-100 ${listing.disabled ? 'bg-gray-50 opacity-60' : ''}`}
                  headerRowClassName="border-b border-gray-200"
                />
              );

              return (
                <div>
                  {/* Bulk action bar */}
                  {selectedListingIds.size > 0 && (
                    <div className="flex flex-wrap items-center gap-3 mb-4 p-3 bg-blue-50 border border-blue-200 rounded-lg">
                      <span className="text-sm font-medium text-blue-800">
                        {selectedListingIds.size} selected
                      </span>
                      <Button
                        className="text-sm h-8 bg-[#6E0114] hover:bg-[#580110] text-[#FFFFF3]"
                        onClick={handleExportAll}
                        disabled={exportingAll || bulkDownloading || bulkExporting}
                        title="Download photos plus FB, Sweetwater and eBay files using the defaults, and open each upload page"
                      >
                        {exportingAll ? <Loader2 className="h-3.5 w-3.5 mr-1.5 animate-spin" /> : <Zap className="h-3.5 w-3.5 mr-1.5" />}
                        {exportingAll ? 'Exporting...' : 'Export All'}
                      </Button>
                      <Button
                        variant="outline"
                        className="text-sm h-8"
                        onClick={() => handleBulkPhotoDownload()}
                        disabled={bulkDownloading}
                      >
                        {bulkDownloading ? <Loader2 className="h-3.5 w-3.5 mr-1.5 animate-spin" /> : <Download className="h-3.5 w-3.5 mr-1.5" />}
                        {bulkDownloading ? 'Downloading...' : 'Download Photos'}
                      </Button>
                      <Button
                        variant="outline"
                        className="text-sm h-8"
                        onClick={handleBulkFbExport}
                        disabled={bulkExporting}
                      >
                        {bulkExporting ? <Loader2 className="h-3.5 w-3.5 mr-1.5 animate-spin" /> : <FileSpreadsheet className="h-3.5 w-3.5 mr-1.5" />}
                        FB Export
                      </Button>
                      <Button
                        variant="outline"
                        className="text-sm h-8"
                        onClick={() => openExportModal('sw')}
                        disabled={openingExport !== null}
                      >
                        {openingExport === 'sw' ? <Loader2 className="h-3.5 w-3.5 mr-1.5 animate-spin" /> : <FileSpreadsheet className="h-3.5 w-3.5 mr-1.5" />}
                        SW Export
                      </Button>
                      <Button
                        variant="outline"
                        className="text-sm h-8"
                        onClick={() => openExportModal('ebay')}
                        disabled={openingExport !== null}
                      >
                        {openingExport === 'ebay' ? <Loader2 className="h-3.5 w-3.5 mr-1.5 animate-spin" /> : <FileSpreadsheet className="h-3.5 w-3.5 mr-1.5" />}
                        eBay Export
                      </Button>
                      <button
                        onClick={() => setSelectedListingIds(new Set())}
                        className="ml-auto text-xs text-blue-600 hover:text-blue-800"
                      >
                        Clear selection
                      </button>
                    </div>
                  )}

                  {/* Active Listings */}
                  {renderListingTable(activeListings, 'Active listings')}

                  {/* Disabled Listings Accordion */}
                  {disabledListings.length > 0 && (
                    <div className="mt-4 border border-gray-200 rounded-lg">
                      <button
                        onClick={() => setShowDisabledListings(!showDisabledListings)}
                        className="w-full flex items-center justify-between px-4 py-3 text-sm font-medium text-gray-600 hover:bg-gray-50 transition-colors rounded-lg"
                      >
                        <div className="flex items-center gap-2">
                          <span className="inline-flex items-center px-2 py-0.5 rounded-full text-xs font-medium bg-red-100 text-red-700">
                            {disabledListings.length}
                          </span>
                          <span>Disabled Listings (Sold)</span>
                        </div>
                        {showDisabledListings ? (
                          <ChevronUp className="h-4 w-4" />
                        ) : (
                          <ChevronDown className="h-4 w-4" />
                        )}
                      </button>
                      {showDisabledListings && (
                        <div className="border-t border-gray-200">
                          <div className="flex flex-wrap items-center justify-between gap-3 px-4 py-3">
                            <div className="relative flex-1 min-w-[200px] max-w-sm">
                              <Search className="absolute left-3 top-1/2 -translate-y-1/2 h-4 w-4 text-gray-400" />
                              <input
                                type="text"
                                placeholder="Search sold listings..."
                                value={disabledSearch}
                                onChange={(e) => { setDisabledSearch(e.target.value); setDisabledPage(1); }}
                                className="w-full pl-9 pr-3 py-2 text-sm border border-gray-300 rounded-lg focus:outline-none focus:ring-2 focus:ring-[#6E0114]"
                              />
                            </div>
                            <span className="text-sm text-gray-500">
                              {filteredDisabled.length === 0
                                ? 'No matches'
                                : `Showing ${disabledStart + 1}-${disabledStart + pagedDisabled.length} of ${filteredDisabled.length}`}
                            </span>
                          </div>

                          {pagedDisabled.length > 0 && (
                            <div className="border-t border-gray-200 max-md:p-3">
                              {renderListingTable(pagedDisabled, 'Disabled listings')}
                            </div>
                          )}

                          {disabledTotalPages > 1 && (
                            <div className="flex items-center justify-between px-4 py-3 border-t border-gray-200">
                              <span className="text-sm text-gray-500">
                                Page {disabledCurrentPage} of {disabledTotalPages}
                              </span>
                              <div className="flex items-center gap-2">
                                <Button
                                  variant="outline"
                                  size="sm"
                                  onClick={() => setDisabledPage(disabledCurrentPage - 1)}
                                  disabled={disabledCurrentPage === 1}
                                >
                                  <ChevronLeft className="h-4 w-4" />
                                  Previous
                                </Button>
                                <Button
                                  variant="outline"
                                  size="sm"
                                  onClick={() => setDisabledPage(disabledCurrentPage + 1)}
                                  disabled={disabledCurrentPage === disabledTotalPages}
                                >
                                  Next
                                  <ChevronRight className="h-4 w-4" />
                                </Button>
                              </div>
                            </div>
                          )}
                        </div>
                      )}
                    </div>
                  )}
                </div>
              );
            })()}
          </div>

          {/* Reverb Scraper - at the bottom of Manage Listings tab */}
          <div className="bg-[#FFFFF3] rounded-lg border border-gray-200 p-6 mt-6">
            <h2 className="text-xl font-semibold text-[#020E1C] mb-4">Reverb Listing Scraper</h2>
            <p className="text-gray-600 mb-6">
              Manually trigger the scraper to refresh your listings from Reverb. This will fetch all
              current listings and update the database.
            </p>

            <div className="flex flex-wrap gap-3">
              <Button
                onClick={runScraper}
                disabled={loading}
                className="bg-[#6E0114] hover:bg-[#580110] text-[#FFFFF3] font-semibold px-6 py-3"
              >
                {loading ? (
                  <>
                    <Loader2 className="h-5 w-5 mr-2 animate-spin" />
                    Running Scraper...
                  </>
                ) : (
                  <>
                    <Play className="h-5 w-5 mr-2" />
                    Run Scraper
                  </>
                )}
              </Button>
              <Button
                onClick={initializeOriginalPrices}
                disabled={initPricesLoading}
                variant="outline"
                className="font-semibold px-6 py-3"
              >
                {initPricesLoading ? (
                  <>
                    <Loader2 className="h-5 w-5 mr-2 animate-spin" />
                    Initializing...
                  </>
                ) : (
                  'Initialize Sale Prices'
                )}
              </Button>
            </div>

            {result && (
              <div className="mt-6">
                <div
                  className={`flex items-center gap-2 p-4 rounded-lg ${
                    result.success
                      ? 'bg-green-50 border border-green-200 text-green-800'
                      : 'bg-red-50 border border-red-200 text-red-800'
                  }`}
                >
                  {result.success ? (
                    <CheckCircle className="h-5 w-5 flex-shrink-0" />
                  ) : (
                    <XCircle className="h-5 w-5 flex-shrink-0" />
                  )}
                  <span className="font-medium">{result.message}</span>
                </div>

                {result.output && result.output.length > 0 && (
                  <div className="mt-4">
                    <h3 className="text-sm font-semibold text-gray-700 mb-2">Output:</h3>
                    <pre className="bg-gray-900 text-gray-100 p-4 rounded-lg text-sm overflow-x-auto max-h-96 overflow-y-auto">
                      {result.output.join('\n')}
                    </pre>
                  </div>
                )}

                {result.errors && result.errors.length > 0 && (
                  <div className="mt-4">
                    <h3 className="text-sm font-semibold text-red-700 mb-2">Errors:</h3>
                    <pre className="bg-red-900 text-red-100 p-4 rounded-lg text-sm overflow-x-auto max-h-48 overflow-y-auto">
                      {result.errors.join('\n')}
                    </pre>
                  </div>
                )}

                {result.error && (
                  <div className="mt-4">
                    <h3 className="text-sm font-semibold text-red-700 mb-2">Error Details:</h3>
                    <pre className="bg-red-50 text-red-800 p-4 rounded-lg text-sm">{result.error}</pre>
                  </div>
                )}
              </div>
            )}
          </div>

          <div className="bg-[#FFFFF3] rounded-lg border border-gray-200 p-6 mt-6">
            {/* Featured guitar picker. One guitar sits in the homepage hero; choosing
                another replaces it. Sold and disabled listings are excluded because the
                hero will not show them. */}
            {(() => {
              const current = listings.find(l => l.featured && !l.disabled);
              const query = featuredSearch.trim().toLowerCase();
              const matches = query
                ? listings
                    .filter(l => !l.disabled && l.listing_title?.toLowerCase().includes(query))
                    .slice(0, 6)
                : [];

              return (
                <>
                  <div className="flex flex-wrap items-center justify-between gap-3">
                    <div>
                      <h2 className="text-xl font-semibold text-[#020E1C]">
                        Featured on the homepage
                      </h2>
                      <p className="mt-1 text-sm text-gray-600">
                        {current
                          ? `Currently showing "${current.listing_title}" in the hero.`
                          : 'Nothing is featured — the hero hides the slot.'}
                      </p>
                    </div>
                    {current && (
                      <Button
                        onClick={clearFeatured}
                        disabled={savingFeatured}
                        variant="outline"
                        className="text-sm"
                      >
                        {savingFeatured ? <Loader2 className="h-4 w-4 animate-spin" /> : 'Clear'}
                      </Button>
                    )}
                  </div>

                  <div className="mt-3">
                    <Input
                      type="search"
                      value={featuredSearch}
                      onChange={e => setFeaturedSearch(e.target.value)}
                      placeholder="Search a listing to feature..."
                      className="max-w-md bg-[#FFFFF3]"
                    />
                  </div>

                  {featuredError && (
                    <p className="mt-2 text-sm text-red-600">{featuredError}</p>
                  )}

                  {query && matches.length === 0 && (
                    <p className="mt-2 text-sm text-gray-500">No live listings match that.</p>
                  )}

                  {matches.length > 0 && (
                    <ul className="mt-3 divide-y divide-gray-200 rounded-md border border-gray-200 bg-[#FFFFF3]">
                      {matches.map(listing => (
                        <li
                          key={listing.id}
                          className="flex items-center justify-between gap-3 px-3 py-2"
                        >
                          <span className="min-w-0 flex-1 truncate text-sm text-[#020E1C]">
                            {listing.listing_title}
                          </span>
                          {listing.featured ? (
                            <span className="text-xs font-semibold text-[#6E0114] uppercase">
                              Featured
                            </span>
                          ) : (
                            <Button
                              onClick={() => setFeatured(listing.id)}
                              disabled={savingFeatured}
                              className="bg-[#6E0114] text-[#FFFFF3] hover:bg-[#580110] text-xs"
                            >
                              Feature
                            </Button>
                          )}
                        </li>
                      ))}
                    </ul>
                  )}
                </>
              );
            })()}
          </div>
        </TabsContent>

        {/* Messages Tab */}
        <TabsContent value="messages">
          <div className="bg-[#FFFFF3] rounded-lg border border-gray-200 p-6">
            <div className="flex flex-wrap items-center justify-between gap-3 mb-4">
              <div className="min-w-0">
                <h2 className="text-xl font-semibold text-[#020E1C] flex items-center gap-2">
                  <MessageSquare className="h-5 w-5" />
                  Customer Messages
                </h2>
                <p className="text-gray-600 text-sm mt-1">View and respond to customer inquiries</p>
              </div>
              <div className="flex flex-wrap items-center gap-2">
                <Button
                  onClick={() => setShowNewMessageModal(true)}
                  className="bg-[#6E0114] hover:bg-[#580110] text-[#FFFFF3] text-sm"
                >
                  <Send className="h-4 w-4 mr-2" />
                  New Message
                </Button>
                <Button
                  onClick={fetchConversations}
                  disabled={loadingConversations}
                  variant="outline"
                  className="text-sm"
                >
                  {loadingConversations ? <Loader2 className="h-4 w-4 animate-spin" /> : 'Refresh'}
                </Button>
              </div>
            </div>

            {/* Messages count */}
            <div className="mb-4">
              <span className="text-sm text-gray-500">
                {conversations.length} conversation{conversations.length !== 1 ? 's' : ''}
                {conversations.reduce((sum, c) => sum + c.unreadCount, 0) > 0 && (
                  <span className="ml-2 px-2 py-0.5 bg-red-100 text-red-900 rounded-full text-xs">
                    {conversations.reduce((sum, c) => sum + c.unreadCount, 0)} unread
                  </span>
                )}
              </span>
            </div>

            {loadingConversations && conversations.length === 0 ? (
              <div className="flex justify-center py-8">
                <Loader2 className="h-8 w-8 animate-spin text-gray-400" />
              </div>
            ) : conversations.length === 0 ? (
              <div className="text-center py-8">
                <MessageSquare className="h-12 w-12 mx-auto text-gray-300 mb-3" />
                <p className="text-gray-500">No messages yet</p>
                <p className="text-gray-400 text-sm">When customers send messages, they&apos;ll appear here</p>
              </div>
            ) : (
              <div className="space-y-3">
                {conversations.map(conversation => (
                  <div
                    key={conversation.id}
                    className={`border rounded-lg p-4 ${conversation.unreadCount > 0 ? 'bg-red-50 border-red-200' : 'border-gray-200'}`}
                  >
                    <div className="flex items-start gap-4">
                      {/* Listing Image */}
                      <div className="relative w-16 h-16 rounded-lg overflow-hidden bg-gray-100 flex-shrink-0">
                        {conversation.listingImage ? (
                          <Image
                            src={conversation.listingImage}
                            alt={conversation.listingTitle || 'Listing'}
                            fill
                            sizes="64px"
                            className="object-cover"
                          />
                        ) : (
                          <div className="w-full h-full flex items-center justify-center text-2xl">
                            🎸
                          </div>
                        )}
                      </div>

                      {/* Conversation Info */}
                      <div className="flex-1 min-w-0">
                        <div className="flex items-center justify-between gap-2 mb-1">
                          <div className="flex items-center gap-2 min-w-0">
                            {conversation.unreadCount > 0 && (
                              <Circle className="h-2 w-2 fill-[#6E0114] text-[#6E0114] flex-shrink-0" />
                            )}
                            <span className="font-semibold text-[#020E1C] truncate">
                              {conversation.otherUserName}
                            </span>
                            {conversation.unreadCount > 0 && (
                              <span className="px-2 py-0.5 bg-[#6E0114] text-[#FFFFF3] rounded-full text-xs flex-shrink-0">
                                {conversation.unreadCount} new
                              </span>
                            )}
                          </div>
                          <span className="text-xs text-gray-500 flex-shrink-0">
                            {formatTimeAgo(conversation.lastMessageAt)}
                          </span>
                        </div>

                        {conversation.listingTitle && (
                          <p className="text-sm text-gray-500 truncate mb-1">
                            Re: {conversation.listingTitle}
                          </p>
                        )}

                        <p className={`text-sm truncate ${conversation.unreadCount > 0 ? 'font-medium text-[#020E1C]' : 'text-gray-600'}`}>
                          {conversation.lastMessage || 'No messages yet'}
                        </p>

                        {/* Action Buttons */}
                        <div className="flex flex-wrap items-center gap-2 mt-3">
                          {replyingToId === conversation.id ? (
                            <div className="flex flex-wrap items-center gap-2 w-full">
                              <Input
                                ref={replyInputRef}
                                type="text"
                                placeholder="Type a quick reply..."
                                value={replyText}
                                onChange={(e) => setReplyText(e.target.value)}
                                disabled={sendingReply}
                                className="flex-1 min-w-0 text-sm h-8"
                                onKeyDown={(e) => {
                                  if (e.key === 'Enter') sendReply(conversation);
                                  if (e.key === 'Escape') cancelReply();
                                }}
                              />
                              <Button
                                size="sm"
                                onClick={() => sendReply(conversation)}
                                disabled={!replyText.trim() || sendingReply}
                                className="bg-[#6E0114] hover:bg-[#580110] text-[#FFFFF3] h-8 px-3"
                              >
                                {sendingReply ? (
                                  <Loader2 className="h-3 w-3 animate-spin" />
                                ) : (
                                  <Send className="h-3 w-3" />
                                )}
                              </Button>
                              <Button
                                size="sm"
                                variant="outline"
                                onClick={cancelReply}
                                className="h-8 px-3"
                              >
                                <X className="h-3 w-3" />
                              </Button>
                            </div>
                          ) : (
                            <>
                              <Button
                                size="sm"
                                variant="outline"
                                onClick={() => startReply(conversation.id)}
                                className="text-xs h-7"
                              >
                                <Send className="h-3 w-3 mr-1" />
                                Quick Reply
                              </Button>
                              <Link href={`/messages/${conversation.id}?from=admin`}>
                                <Button
                                  size="sm"
                                  variant="outline"
                                  className="text-xs h-7"
                                >
                                  <ExternalLink className="h-3 w-3 mr-1" />
                                  View Full Chat
                                </Button>
                              </Link>
                            </>
                          )}
                        </div>
                      </div>
                    </div>
                  </div>
                ))}
              </div>
            )}
          </div>

          {/* New Message Modal */}
          {newMessageModalUsed && (
            <NewMessageModal
              isOpen={showNewMessageModal}
              onClose={() => setShowNewMessageModal(false)}
              onConversationCreated={fetchConversations}
            />
          )}
        </TabsContent>

        {/* Offers Tab */}
        <TabsContent value="offers">
          <div className="bg-[#FFFFF3] rounded-lg border border-gray-200 p-6">
            <div className="flex flex-wrap items-center justify-between gap-3 mb-4">
              <div className="min-w-0">
                <h2 className="text-xl font-semibold text-[#020E1C] flex items-center gap-2">
                  <Tag className="h-5 w-5" />
                  Manage Offers
                </h2>
                <p className="text-gray-600 text-sm mt-1">Review and respond to buyer offers</p>
              </div>
              <Button
                onClick={fetchOffers}
                disabled={loadingOffers}
                variant="outline"
                className="text-sm"
              >
                {loadingOffers ? <Loader2 className="h-4 w-4 animate-spin" /> : 'Refresh'}
              </Button>
            </div>

            {/* Filters */}
            <div className="flex flex-wrap gap-4 mb-4 pb-4 border-b border-gray-100">
              <div className="flex items-center gap-2">
                <Filter className="h-4 w-4 text-gray-500" />
                <span className="text-sm text-gray-600">Filter:</span>
              </div>
              <div className="flex items-center gap-2">
                <label className="text-sm text-gray-600">Status:</label>
                <select
                  value={offerStatusFilter}
                  onChange={(e) => setOfferStatusFilter(e.target.value)}
                  className="text-sm border border-gray-300 rounded px-2 py-1 focus:ring-2 focus:ring-[#6E0114] focus:border-transparent outline-none"
                >
                  <option value="all">All</option>
                  <option value="active">Active</option>
                  <option value="accepted">Accepted</option>
                  <option value="declined">Declined</option>
                  <option value="expired">Expired</option>
                </select>
              </div>
              {offerStatusFilter !== 'all' && (
                <Button
                  variant="outline"
                  size="sm"
                  onClick={() => setOfferStatusFilter('all')}
                  className="text-xs"
                >
                  Clear Filter
                </Button>
              )}
            </div>

            {/* Offers count */}
            <div className="mb-4">
              <span className="text-sm text-gray-500">
                Showing {filteredConversationOffers.length} of {conversationOffers.length} offers
                {conversationOffers.filter(o => o.offerStatus === 'active').length > 0 && (
                  <span className="ml-2 px-2 py-0.5 bg-red-100 text-red-900 rounded-full text-xs">
                    {conversationOffers.filter(o => o.offerStatus === 'active').length} active
                  </span>
                )}
              </span>
            </div>

            {loadingOffers && conversationOffers.length === 0 ? (
              <div className="flex justify-center py-8">
                <Loader2 className="h-8 w-8 animate-spin text-gray-400" />
              </div>
            ) : conversationOffers.length === 0 ? (
              <div className="text-center py-8">
                <Tag className="h-12 w-12 mx-auto text-gray-300 mb-3" />
                <p className="text-gray-500">No offers yet</p>
                <p className="text-gray-400 text-sm">When buyers make offers, they&apos;ll appear here</p>
              </div>
            ) : filteredConversationOffers.length === 0 ? (
              <div className="text-center py-8">
                <Filter className="h-12 w-12 mx-auto text-gray-300 mb-3" />
                <p className="text-gray-500">No offers match your filter</p>
                <Button
                  variant="outline"
                  size="sm"
                  onClick={() => setOfferStatusFilter('all')}
                  className="mt-2"
                >
                  Clear Filter
                </Button>
              </div>
            ) : (
              <div className="space-y-3">
                {filteredConversationOffers.map(offer => (
                  <Link key={offer.id} href={`/messages/${offer.id}?from=admin`}>
                    <div className="flex items-center gap-4 p-4 border border-gray-200 rounded-lg hover:border-[#6E0114] hover:shadow-sm transition-all cursor-pointer">
                      {/* Listing Image */}
                      <div className="relative w-16 h-16 rounded-lg overflow-hidden bg-gray-100 flex-shrink-0">
                        {offer.listingImage ? (
                          <Image
                            src={offer.listingImage}
                            alt={offer.listingTitle || 'Listing'}
                            fill
                            sizes="64px"
                            className="object-cover"
                          />
                        ) : (
                          <div className="w-full h-full flex items-center justify-center text-2xl">
                            🎸
                          </div>
                        )}
                      </div>

                      {/* Offer Info */}
                      <div className="flex-1 min-w-0">
                        <div className="flex items-center gap-2 mb-1">
                          <span className="font-medium text-[#020E1C] truncate">
                            {offer.buyerName}
                          </span>
                          <span className={`px-2 py-0.5 rounded-full text-xs font-medium ${
                            offer.offerStatus === 'active' ? 'bg-red-100 text-red-900' :
                            offer.offerStatus === 'accepted' ? 'bg-green-100 text-green-800' :
                            offer.offerStatus === 'declined' ? 'bg-red-100 text-red-800' :
                            'bg-gray-100 text-gray-600'
                          }`}>
                            {offer.offerStatus}
                          </span>
                        </div>
                        <p className="text-sm text-gray-600 truncate mb-1">
                          {offer.listingTitle || 'Unknown Listing'}
                        </p>
                        <div className="flex items-center gap-3 text-sm">
                          <span className="font-semibold text-[#6E0114]">
                            {offer.offerStatus === 'accepted'
                              ? `Accepted: $${offer.acceptedAmount?.toLocaleString()}`
                              : offer.activeOfferAmount
                                ? `Offer: $${offer.activeOfferAmount.toLocaleString()}`
                                : 'No active offer'
                            }
                          </span>
                          {offer.listingPrice && (
                            <span className="text-gray-400">
                              Listed: ${offer.listingPrice.toLocaleString()}
                            </span>
                          )}
                        </div>
                      </div>

                      {/* Time */}
                      <div className="text-right flex-shrink-0">
                        <span className="text-xs text-gray-400">
                          {formatTimeAgo(offer.lastMessageAt)}
                        </span>
                        <div className="mt-1">
                          <ExternalLink className="h-4 w-4 text-gray-400" />
                        </div>
                      </div>
                    </div>
                  </Link>
                ))}
              </div>
            )}
          </div>
        </TabsContent>

        {/* Orders Tab */}
        <TabsContent value="orders">
          {orderSource === 'reverb' ? (
            <ReverbOrdersTab sourceSwitch={<OrderSourceSwitch source={orderSource} onChange={setOrderSource} />} />
          ) : orderSource === 'ebay' ? (
            <EbayOrdersTab sourceSwitch={<OrderSourceSwitch source={orderSource} onChange={setOrderSource} />} />
          ) : orderSource !== 'shop' ? (
            <BookSalesTab
              marketplace={orderSource}
              sourceSwitch={<OrderSourceSwitch source={orderSource} onChange={setOrderSource} />}
            />
          ) : (
          <div className="bg-[#FFFFF3] rounded-lg border border-gray-200 p-6">
            <div className="flex flex-wrap items-center justify-between gap-3 mb-4">
              <div className="min-w-0">
                <h2 className="text-xl font-semibold text-[#020E1C] flex items-center gap-2">
                  <Receipt className="h-5 w-5" />
                  All Orders
                </h2>
                <p className="text-gray-600 text-sm mt-1">View all customer orders</p>
              </div>
              <Button
                onClick={fetchOrders}
                disabled={loadingOrders}
                variant="outline"
                className="text-sm"
              >
                {loadingOrders ? <Loader2 className="h-4 w-4 animate-spin" /> : 'Refresh'}
              </Button>
            </div>

            <OrderSourceSwitch source={orderSource} onChange={setOrderSource} />

            {orders.length > 0 && (
              <OrderQuickFilters orders={orders} filters={orderFilters} onChange={setOrderFilters} />
            )}

            {/* Orders count */}
            <div className="mb-4">
              <span className="text-sm text-gray-500">
                {filteredOrders.length === orders.length
                  ? `${orders.length} order${orders.length !== 1 ? 's' : ''}`
                  : `Showing ${filteredOrders.length} of ${orders.length} orders`}
              </span>
            </div>

            {loadingOrders && orders.length === 0 ? (
              <div className="flex justify-center py-8">
                <Loader2 className="h-8 w-8 animate-spin text-gray-400" />
              </div>
            ) : orders.length === 0 ? (
              <div className="text-center py-8">
                <Receipt className="h-12 w-12 mx-auto text-gray-300 mb-3" />
                <p className="text-gray-500">No orders yet</p>
                <p className="text-gray-400 text-sm">When customers complete purchases, they&apos;ll appear here</p>
              </div>
            ) : filteredOrders.length === 0 ? (
              <div className="text-center py-8">
                <Filter className="h-12 w-12 mx-auto text-gray-300 mb-3" />
                <p className="text-gray-500">No orders match these filters</p>
                <Button
                  variant="outline"
                  size="sm"
                  onClick={() => setOrderFilters(NO_ORDER_FILTERS)}
                  className="mt-2"
                >
                  Clear filters
                </Button>
              </div>
            ) : (
              <ResponsiveTable
                label="Orders"
                columns={orderColumns}
                rows={filteredOrders}
                rowKey={(order) => order.id}
                rowClassName={() => 'border-b border-gray-100 hover:bg-gray-50'}
                headerRowClassName="border-b border-gray-200"
              />
            )}
          </div>
          )}
        </TabsContent>

        {/* Users Tab */}
        <TabsContent value="users">
          <UsersTab />
        </TabsContent>

        {/* Analytics Tab */}
        <TabsContent value="analytics">
          <AnalyticsTab />
        </TabsContent>
      </Tabs>

      {/* Deactivate -> edit transaction prompt */}
      <Dialog
        open={deactivatePrompt !== null}
        onOpenChange={(open) => { if (!open) setDeactivatePrompt(null); }}
      >
        <DialogContent className="max-w-sm">
          <DialogHeader>
            <DialogTitle>
              {deactivatePrompt?.transactionId ? 'Edit this listing’s transaction?' : 'Listing deactivated'}
            </DialogTitle>
          </DialogHeader>
          {deactivatePrompt?.showMarketplaceLinks && (
            <div className="py-2">
              <p className="text-sm text-gray-600 mb-2">Take it down on the other marketplaces:</p>
              <div className="grid grid-cols-2 gap-2">
                {MARKETPLACE_LISTINGS_PAGES.map(({ name, url }) => (
                  <a
                    key={name}
                    href={appLink(url)}
                    target="_blank"
                    rel="noopener noreferrer"
                    className="inline-flex items-center justify-center gap-1.5 rounded border border-gray-300 px-3 py-2.5 text-sm font-medium text-gray-800 hover:bg-gray-50"
                  >
                    {name}
                    <ExternalLink className="h-3.5 w-3.5" />
                  </a>
                ))}
              </div>
            </div>
          )}
          {deactivatePrompt?.transactionId ? (
            <>
              <p className="text-sm text-gray-600 py-2">
                The listing was deactivated. Would you like to edit its transaction in Finances?
              </p>
              <DialogFooter>
                <Button variant="outline" onClick={() => setDeactivatePrompt(null)}>
                  No
                </Button>
                <Button
                  className="bg-[#6E0114] hover:bg-[#580110] text-[#FFFFF3]"
                  onClick={() => {
                    const txnId = deactivatePrompt?.transactionId;
                    setDeactivatePrompt(null);
                    if (txnId) router.push(`/finances?editTxn=${txnId}`);
                  }}
                >
                  Yes, edit transaction
                </Button>
              </DialogFooter>
            </>
          ) : (
            <DialogFooter>
              <Button variant="outline" onClick={() => setDeactivatePrompt(null)}>
                Done
              </Button>
            </DialogFooter>
          )}
        </DialogContent>
      </Dialog>

      {/* Mounted from first use on, so their code is only fetched when one is opened. */}
      {exportListings && (
        <>
          <SweetwaterExportModal
            open={swExportOpen}
            onOpenChange={setSwExportOpen}
            listings={exportListings}
          />

          <EbayExportModal
            open={ebayExportOpen}
            onOpenChange={setEbayExportOpen}
            listings={exportListings}
          />
        </>
      )}

      {reservationDialogUsed && (
        <ReservationDialog
          isOpen={!!reservingListing}
          onClose={() => setReservingListing(null)}
          onSaved={handleReservationCreated}
          listing={reservingListing}
        />
      )}

      {newListingDialogUsed && (
        <NewListingDialog
          isOpen={newListingOpen}
          onClose={() => setNewListingOpen(false)}
          onCreated={(created) => {
            setListings(prev => [
              {
                ...created,
                reservation_id: null,
                reservation_type: null,
                reservation_type_label: null,
                reservation_status: null,
                reservation_user_name: null,
                reservation_unassigned: false,
              },
              ...prev,
            ]);
            setNewListingOpen(false);
            showToast(`${created.listing_title} is live on the shop`, 'success');
          }}
        />
      )}
    </div>
  );
}
