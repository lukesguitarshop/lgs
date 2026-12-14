'use client';

import { useState, useEffect, useCallback } from 'react';
import { useParams, useRouter } from 'next/navigation';
import Link from 'next/link';
import { api } from '@/lib/api';
import { readAdminCache, useCachedState } from '@/lib/admin-cache';
import { openImpersonationTab, impersonationErrorMessage } from '@/lib/impersonation';
import { useAuth } from '@/contexts/AuthContext';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import { ResponsiveTable, type ResponsiveColumn } from '@/components/ui/responsive-table';
import { CopyButton } from '@/components/ui/copy-button';
import {
  ArrowLeft,
  Loader2,
  User,
  Mail,
  ShieldCheck,
  UserX,
  Calendar,
  MapPin,
  Package,
  Receipt,
  Pencil,
  Check,
  X,
  Copy,
  ChevronDown,
  ChevronUp,
  ShieldX,
  DollarSign,
  Activity,
  LogIn,
  Star,
  MessageSquare,
  ExternalLink,
} from 'lucide-react';
import { ActivityIcon } from '@/components/admin/activity-events';
import { NewMessageModal } from '@/components/admin/NewMessageModal';

interface UserDetail {
  id: string;
  email: string | null;
  fullName: string;
  isAdmin: boolean;
  isSeller?: boolean;
  isGuest: boolean;
  emailVerified: boolean;
  createdAt: string;
  guestSessionId: string | null;
  shippingAddress: {
    fullName: string;
    line1: string;
    line2: string | null;
    city: string;
    state: string;
    postalCode: string;
    country: string;
  } | null;
}

interface OrderItem {
  listingId: string;
  listingTitle: string;
  price: number;
  currency: string;
  quantity: number;
}

interface ActivityEntry {
  id: string;
  type: string;
  description: string;
  listingId: string | null;
  createdAt: string;
}

interface UserOrder {
  id: string;
  paymentMethod: string;
  items: OrderItem[];
  shippingAddress: {
    fullName: string;
    line1: string;
    line2: string | null;
    city: string;
    state: string;
    postalCode: string;
    country: string;
  };
  totalAmount: number;
  currency: string;
  status: string;
  createdAt: string;
  trackingCarrier: string | null;
  trackingNumber: string | null;
}

export default function AdminUserDetailPage() {
  const params = useParams();
  const router = useRouter();
  const userId = params.id as string;
  const { isAdmin, isLoading: authLoading, isAuthenticated, setShowLoginModal, user: currentUser } = useAuth();

  // Kept per customer across visits: going back to someone you just looked at shows
  // their page at once while the four requests below refresh it.
  const [user, setUser, hadUser] = useCachedState<UserDetail | null>(`admin:user:${userId}`, null);
  const [orders, setOrders, hadOrders] = useCachedState<UserOrder[]>(`admin:user-orders:${userId}`, []);
  const [storeCredit, setStoreCredit] = useState<number | null>(null);
  const [storeCreditHistory, setStoreCreditHistory] = useState<{ type: string; amount: number; reason: string; createdAt: string }[]>([]);
  const [editingCredit, setEditingCredit] = useState(false);
  const [editCreditValue, setEditCreditValue] = useState('');
  const [savingCredit, setSavingCredit] = useState(false);
  const [activity, setActivity, hadActivity] = useCachedState<ActivityEntry[]>(`admin:user-activity:${userId}`, []);
  const [loadingActivity, setLoadingActivity] = useState(!hadActivity);
  const [loading, setLoading] = useState(!hadUser);
  const [loadingOrders, setLoadingOrders] = useState(!hadOrders);
  const [error, setError] = useState<string | null>(null);
  const [impersonating, setImpersonating] = useState(false);
  const [showMessageModal, setShowMessageModal] = useState(false);
  // Review request: an optional note from Luke, plus the result banner.
  const [reviewNote, setReviewNote] = useState('');
  const [requestingReview, setRequestingReview] = useState(false);
  const [reviewRequestResult, setReviewRequestResult] = useState<
    { ok: boolean; message: string } | null
  >(null);
  const [impersonateError, setImpersonateError] = useState<string | null>(null);

  // Edit state
  const [editing, setEditing] = useState(false);
  const [editFullName, setEditFullName] = useState('');
  const [editEmail, setEditEmail] = useState('');
  const [editIsAdmin, setEditIsAdmin] = useState(false);
  const [editIsSeller, setEditIsSeller] = useState(false);
  const [editEmailVerified, setEditEmailVerified] = useState(false);
  const [saving, setSaving] = useState(false);

  // Shipping address edit state
  const [editShippingFullName, setEditShippingFullName] = useState('');
  const [editShippingLine1, setEditShippingLine1] = useState('');
  const [editShippingLine2, setEditShippingLine2] = useState('');
  const [editShippingCity, setEditShippingCity] = useState('');
  const [editShippingState, setEditShippingState] = useState('');
  const [editShippingPostalCode, setEditShippingPostalCode] = useState('');
  const [editShippingCountry, setEditShippingCountry] = useState('');

  // Order expansion
  const [expandedOrderId, setExpandedOrderId] = useState<string | null>(null);

  // Copy state
  const [copiedAddress, setCopiedAddress] = useState(false);

  const fetchUser = useCallback(async () => {
    setLoading(!readAdminCache(`admin:user:${userId}`));
    setError(null);
    try {
      const data = await api.authGet<UserDetail>(`/admin/users/${userId}`);
      setUser(data);
      setEditFullName(data.fullName);
      setEditEmail(data.email || '');
      setEditIsAdmin(data.isAdmin);
      setEditIsSeller(!!data.isSeller);
      setEditEmailVerified(data.emailVerified);
      // Set shipping address edit state
      if (data.shippingAddress) {
        setEditShippingFullName(data.shippingAddress.fullName || '');
        setEditShippingLine1(data.shippingAddress.line1 || '');
        setEditShippingLine2(data.shippingAddress.line2 || '');
        setEditShippingCity(data.shippingAddress.city || '');
        setEditShippingState(data.shippingAddress.state || '');
        setEditShippingPostalCode(data.shippingAddress.postalCode || '');
        setEditShippingCountry(data.shippingAddress.country || '');
      }
    } catch (err) {
      console.error('Failed to fetch user:', err);
      setError(err instanceof Error ? err.message : 'Failed to load user');
    } finally {
      setLoading(false);
    }
  }, [userId, setUser]);

  const fetchOrders = useCallback(async () => {
    setLoadingOrders(!readAdminCache(`admin:user-orders:${userId}`));
    try {
      const data = await api.authGet<UserOrder[]>(`/admin/users/${userId}/orders`);
      setOrders(data);
    } catch (err) {
      console.error('Failed to fetch orders:', err);
    } finally {
      setLoadingOrders(false);
    }
  }, [userId, setOrders]);

  const handleRequestReview = async () => {
    setRequestingReview(true);
    setReviewRequestResult(null);
    try {
      const res = await api.authPost<{ messaged: boolean; emailed: boolean; message: string }>(
        `/admin/users/${userId}/request-review`,
        { note: reviewNote.trim() || null }
      );
      setReviewRequestResult({ ok: true, message: res.message });
      setReviewNote('');
    } catch (err) {
      setReviewRequestResult({
        ok: false,
        message: err instanceof Error ? err.message : 'Could not send the review request.',
      });
    } finally {
      setRequestingReview(false);
    }
  };

  const handleImpersonate = async () => {
    setImpersonating(true);
    setImpersonateError(null);
    try {
      await openImpersonationTab(userId, user?.isGuest ? '/' : undefined);
    } catch (err) {
      console.error('Failed to impersonate user:', err);
      setImpersonateError(impersonationErrorMessage(err));
    } finally {
      setImpersonating(false);
    }
  };

  const handleSaveCredit = async () => {
    const newBalance = parseFloat(editCreditValue);
    if (isNaN(newBalance) || newBalance < 0) return;
    setSavingCredit(true);
    try {
      const data = await api.authPost<{ balance: number; history: { type: string; amount: number; reason: string; createdAt: string }[] }>(
        `/admin/users/${userId}/store-credit`,
        { newBalance }
      );
      setStoreCredit(data.balance);
      setStoreCreditHistory(data.history);
      setEditingCredit(false);
    } catch (err) {
      console.error('Failed to update store credit:', err);
    } finally {
      setSavingCredit(false);
    }
  };

  const fetchActivity = useCallback(async () => {
    setLoadingActivity(!readAdminCache(`admin:user-activity:${userId}`));
    try {
      const data = await api.authGet<ActivityEntry[]>(`/admin/users/${userId}/activity`);
      setActivity(data);
    } catch (err) {
      console.error('Failed to fetch activity:', err);
    } finally {
      setLoadingActivity(false);
    }
  }, [userId, setActivity]);

  const fetchStoreCredit = useCallback(async () => {
    try {
      const data = await api.authGet<{ balance: number; history: { type: string; amount: number; reason: string; createdAt: string }[] }>(`/admin/users/${userId}/store-credit`);
      setStoreCredit(data.balance);
      setStoreCreditHistory(data.history);
    } catch (err) {
      console.error('Failed to fetch store credit:', err);
    }
  }, [userId]);

  useEffect(() => {
    if (isAdmin && userId) {
      fetchUser();
      fetchOrders();
      fetchStoreCredit();
      fetchActivity();
    }
  }, [isAdmin, userId, fetchUser, fetchOrders, fetchStoreCredit, fetchActivity]);

  const handleSave = async () => {
    if (!user) return;

    setSaving(true);
    try {
      // Build shipping address object if any field is filled
      const hasShippingAddress = editShippingLine1 || editShippingCity;
      const shippingAddress = hasShippingAddress ? {
        fullName: editShippingFullName || editFullName,
        line1: editShippingLine1,
        line2: editShippingLine2 || null,
        city: editShippingCity,
        state: editShippingState,
        postalCode: editShippingPostalCode,
        country: editShippingCountry || 'US',
      } : null;

      const updated = await api.authPut<UserDetail>(`/admin/users/${userId}`, {
        fullName: editFullName,
        email: editEmail || null,
        isAdmin: editIsAdmin,
        isSeller: editIsSeller,
        emailVerified: editEmailVerified,
        shippingAddress,
      });
      setUser(updated);
      setEditing(false);
    } catch (err) {
      console.error('Failed to update user:', err);
      alert(err instanceof Error ? err.message : 'Failed to update user');
    } finally {
      setSaving(false);
    }
  };

  const handleCancelEdit = () => {
    if (user) {
      setEditFullName(user.fullName);
      setEditEmail(user.email || '');
      setEditIsAdmin(user.isAdmin);
      setEditIsSeller(!!user.isSeller);
      setEditEmailVerified(user.emailVerified);
      // Reset shipping address
      if (user.shippingAddress) {
        setEditShippingFullName(user.shippingAddress.fullName || '');
        setEditShippingLine1(user.shippingAddress.line1 || '');
        setEditShippingLine2(user.shippingAddress.line2 || '');
        setEditShippingCity(user.shippingAddress.city || '');
        setEditShippingState(user.shippingAddress.state || '');
        setEditShippingPostalCode(user.shippingAddress.postalCode || '');
        setEditShippingCountry(user.shippingAddress.country || '');
      } else {
        setEditShippingFullName('');
        setEditShippingLine1('');
        setEditShippingLine2('');
        setEditShippingCity('');
        setEditShippingState('');
        setEditShippingPostalCode('');
        setEditShippingCountry('');
      }
    }
    setEditing(false);
  };

  const copyToClipboard = (text: string) => {
    navigator.clipboard.writeText(text);
  };

  const copyFullAddress = () => {
    if (!user?.shippingAddress) return;
    const addr = user.shippingAddress;
    const fullAddress = [
      addr.fullName,
      addr.line1,
      addr.line2,
      `${addr.city}, ${addr.state} ${addr.postalCode}`,
      addr.country,
    ]
      .filter(Boolean)
      .join('\n');
    navigator.clipboard.writeText(fullAddress);
    setCopiedAddress(true);
    setTimeout(() => setCopiedAddress(false), 2000);
  };

  const formatDate = (dateString: string) => {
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
      default:
        return status;
    }
  };

  if (authLoading) {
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
              ? "You don't have permission to access this page."
              : 'Please sign in with an admin account to access this page.'}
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
              <Button variant="outline" className="w-full py-3">
                <ArrowLeft className="h-4 w-4 mr-2" />
                Back to Home
              </Button>
            </Link>
          </div>
        </div>
      </div>
    );
  }

  if (loading) {
    return (
      <div className="max-w-4xl lg:max-w-6xl xl:max-w-7xl mx-auto">
        <div className="mb-6">
          <Link
            href="/admin"
            className="inline-flex items-center text-gray-600 hover:text-[#020E1C] transition-colors"
          >
            <ArrowLeft className="h-4 w-4 mr-2" />
            Back to Admin Portal
          </Link>
        </div>
        <div className="flex justify-center items-center min-h-[400px]">
          <Loader2 className="h-8 w-8 animate-spin text-gray-400" />
        </div>
      </div>
    );
  }

  if (error || !user) {
    return (
      <div className="max-w-4xl lg:max-w-6xl xl:max-w-7xl mx-auto">
        <div className="mb-6">
          <Link
            href="/admin"
            className="inline-flex items-center text-gray-600 hover:text-[#020E1C] transition-colors"
          >
            <ArrowLeft className="h-4 w-4 mr-2" />
            Back to Admin Portal
          </Link>
        </div>
        <div className="bg-red-50 border border-red-200 rounded-lg p-6 text-center">
          <p className="text-red-700">{error || 'User not found'}</p>
          <Button variant="outline" className="mt-4" onClick={() => router.push('/admin')}>
            Go Back
          </Button>
        </div>
      </div>
    );
  }

  type CreditEntry = (typeof storeCreditHistory)[number];
  const creditColumns: ResponsiveColumn<CreditEntry>[] = [
    {
      id: 'date',
      header: 'Date',
      priority: 'key',
      cellClassName: 'text-gray-500 whitespace-nowrap',
      cell: (entry) => new Date(entry.createdAt).toLocaleDateString(),
    },
    {
      id: 'type',
      header: 'Type',
      priority: 'badge',
      cell: (entry) => (
        <span className={`inline-flex items-center px-2 py-0.5 rounded text-xs font-medium ${entry.type === 'credit' ? 'bg-green-100 text-green-700' : 'bg-red-100 text-red-700'}`}>
          {entry.type}
        </span>
      ),
    },
    {
      id: 'amount',
      header: 'Amount',
      priority: 'key',
      cellClassName: (entry) => `font-medium ${entry.type === 'credit' ? 'text-green-600' : 'text-red-600'}`,
      cell: (entry) => `${entry.type === 'credit' ? '+' : '-'}$${entry.amount.toFixed(2)}`,
      mobileCell: (entry) => (
        <span className={`font-medium ${entry.type === 'credit' ? 'text-green-600' : 'text-red-600'}`}>
          {entry.type === 'credit' ? '+' : '-'}${entry.amount.toFixed(2)}
        </span>
      ),
    },
    {
      id: 'reason',
      header: 'Reason',
      priority: 'primary',
      headerClassName: 'pr-0',
      cellClassName: 'pr-0 text-gray-600',
      cell: (entry) => entry.reason,
      mobileCell: (entry) => entry.reason || 'No reason given',
    },
  ];

  const orderColumns: ResponsiveColumn<UserOrder>[] = [
    {
      id: 'id',
      header: 'Order ID',
      priority: 'primary',
      stopRowClick: true,
      cell: (order) => (
        <div className="flex items-center gap-1">
          <Link
            href={`/order/${order.id}?fromUser=${userId}`}
            className="font-mono text-xs text-[#6E0114] hover:underline"
          >
            {order.id.substring(0, 8)}...
          </Link>
          <button
            onClick={() => copyToClipboard(order.id)}
            className="p-1 text-gray-400 hover:text-gray-600"
          >
            <Copy className="h-3 w-3" />
          </button>
        </div>
      ),
      mobileCell: (order) => (
        <Link href={`/order/${order.id}?fromUser=${userId}`} className="font-mono text-[#6E0114] underline">
          Order {order.id.substring(0, 8)}...
        </Link>
      ),
    },
    {
      id: 'date',
      header: 'Date',
      priority: 'key',
      cellClassName: 'text-gray-600 whitespace-nowrap',
      cell: (order) => formatDate(order.createdAt),
    },
    {
      id: 'items',
      header: 'Items',
      priority: 'detail',
      wide: true,
      cell: (order) => (
        <>
          <button
            onClick={() => setExpandedOrderId(expandedOrderId === order.id ? null : order.id)}
            className="flex items-center gap-1 text-xs text-gray-600 hover:text-[#020E1C]"
          >
            {order.items.length} item{order.items.length !== 1 ? 's' : ''}
            {expandedOrderId === order.id ? (
              <ChevronUp className="h-3 w-3" />
            ) : (
              <ChevronDown className="h-3 w-3" />
            )}
          </button>
          {expandedOrderId === order.id && (
            <div className="mt-2 space-y-1">
              {order.items.map((item, idx) => (
                <div key={idx} className="text-xs text-gray-600">
                  <span className="font-medium">{item.listingTitle}</span>
                  <span className="text-gray-400 ml-1">
                    ({item.quantity}x ${item.price.toLocaleString()})
                  </span>
                </div>
              ))}
            </div>
          )}
        </>
      ),
      // The card's Details expander already hides these, so list them outright.
      mobileCell: (order) => (
        <div className="space-y-1">
          {order.items.map((item, idx) => (
            <div key={idx} className="text-xs text-gray-600">
              <span className="font-medium">{item.listingTitle}</span>
              <span className="text-gray-400 ml-1">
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
      cellClassName: 'font-semibold text-[#020E1C]',
      cell: (order) => `$${order.totalAmount.toLocaleString()}`,
    },
    {
      id: 'payment',
      header: 'Payment',
      priority: 'badge',
      cell: (order) => (
        <span
          className={`inline-flex items-center px-2 py-1 rounded-full text-xs font-medium ${
            order.paymentMethod === 'stripe'
              ? 'bg-purple-100 text-purple-700'
              : 'bg-blue-100 text-blue-700'
          }`}
        >
          {order.paymentMethod === 'stripe' ? 'Stripe' : 'PayPal'}
        </span>
      ),
    },
    {
      id: 'status',
      header: 'Status',
      priority: 'badge',
      cell: (order) => (
        <span
          className={`inline-flex items-center px-2 py-1 rounded-full text-xs font-medium ${
            order.status === 'pending' ? 'bg-yellow-100 text-yellow-700' : 'bg-green-100 text-green-700'
          }`}
        >
          {getStatusDisplay(order.status)}
        </span>
      ),
    },
    {
      id: 'tracking',
      header: 'Tracking',
      priority: 'key',
      wide: true,
      isEmpty: (order) => !(order.trackingCarrier && order.trackingNumber),
      emptyLabel: 'No tracking',
      cell: (order) =>
        order.trackingCarrier && order.trackingNumber ? (
          <div>
            <p className="text-xs font-medium text-[#020E1C]">{order.trackingCarrier}</p>
            <p className="text-xs text-gray-600 font-mono">{order.trackingNumber}</p>
          </div>
        ) : (
          <span className="text-xs text-gray-400">No tracking</span>
        ),
      mobileCell: (order) => (
        <div className="flex items-center gap-2">
          <span className="min-w-0 break-all font-mono text-xs">
            {order.trackingCarrier}: {order.trackingNumber}
          </span>
          <CopyButton value={order.trackingNumber!} label="Copy tracking number" />
        </div>
      ),
    },
  ];

  return (
    <div className="max-w-4xl lg:max-w-6xl xl:max-w-7xl mx-auto">
      {/* Back Link */}
      <div className="mb-6">
        <Link
          href="/admin"
          className="inline-flex items-center text-gray-600 hover:text-[#020E1C] transition-colors"
        >
          <ArrowLeft className="h-4 w-4 mr-2" />
          Back to Admin Portal
        </Link>
      </div>

      {/* Page Header */}
      <div className="flex flex-wrap items-center justify-between gap-4 mb-6">
        <div className="min-w-0">
          <h1 className="text-3xl font-bold text-[#020E1C] break-words">{user.fullName}</h1>
          <p className="text-gray-600 break-all">
            {user.email || (user.isGuest ? `Guest (${user.guestSessionId?.slice(0, 8)}...)` : 'No email')}
          </p>
        </div>
        <div className="flex flex-wrap gap-2 items-start">
          {!editing ? (
            <>
              <div className="flex flex-col items-end">
                <Button
                  onClick={handleImpersonate}
                  variant="outline"
                  disabled={impersonating || currentUser?.id === user.id}
                  title={
                    currentUser?.id === user.id
                      ? 'This is your own account'
                      : 'Open a new tab signed in as this customer'
                  }
                >
                  {impersonating ? (
                    <Loader2 className="h-4 w-4 mr-2 animate-spin" />
                  ) : (
                    <LogIn className="h-4 w-4 mr-2" />
                  )}
                  Login as Customer
                </Button>
                {impersonateError && (
                  <p className="text-xs text-red-600 mt-1 max-w-[16rem] text-right">{impersonateError}</p>
                )}
              </div>
              <Button
                onClick={() => setShowMessageModal(true)}
                variant="outline"
                disabled={currentUser?.id === user.id}
                title={currentUser?.id === user.id ? 'This is your own account' : undefined}
              >
                <MessageSquare className="h-4 w-4 mr-2" />
                Message User
              </Button>
              <Button onClick={() => setEditing(true)} className="bg-[#6E0114] hover:bg-[#580110] text-[#FFFFF3]">
                <Pencil className="h-4 w-4 mr-2" />
                Edit User
              </Button>
            </>
          ) : (
            <>
              <Button onClick={handleCancelEdit} variant="outline" disabled={saving}>
                <X className="h-4 w-4 mr-2" />
                Cancel
              </Button>
              <Button onClick={handleSave} className="bg-[#6E0114] hover:bg-[#580110] text-[#FFFFF3]" disabled={saving}>
                {saving ? <Loader2 className="h-4 w-4 mr-2 animate-spin" /> : <Check className="h-4 w-4 mr-2" />}
                Save Changes
              </Button>
            </>
          )}
        </div>
      </div>

      <NewMessageModal
        isOpen={showMessageModal}
        onClose={() => setShowMessageModal(false)}
        recipient={{ id: user.id, fullName: user.fullName, email: user.email }}
      />

      {/* Ask for a review: sends an in-app message and an email in one go. */}
      <div className="mb-6 bg-[#FFFFF3] rounded-lg border border-gray-200 p-6">
        <div className="flex items-center gap-3 mb-2 flex-wrap">
          <Star className="h-5 w-5 text-[#6E0114]" />
          <h2 className="text-lg font-semibold text-[#020E1C]">Request a Review</h2>
        </div>
        <p className="text-sm text-gray-600 mb-4">
          Sends {user.fullName?.split(' ')[0] || 'this customer'} a message in the site inbox and an
          email, both linking to the review form. Their review shows on the shop page alongside the
          Reverb ones.
        </p>

        {user.isGuest ? (
          <p className="text-sm text-gray-500">
            This is a guest checkout with no account, so there&apos;s nowhere to send a request.
          </p>
        ) : (
          <>
            <Input
              value={reviewNote}
              onChange={e => setReviewNote(e.target.value.slice(0, 300))}
              placeholder="Optional note — e.g. &quot;hope the Strat is treating you well!&quot;"
              className="mb-1 max-w-xl bg-[#FFFFF3]"
              disabled={requestingReview}
            />
            <p className="mb-4 text-xs text-gray-500">
              {reviewNote.length}/300 · included in both the message and the email
            </p>

            {!user.email && (
              <p className="mb-3 text-sm text-amber-700">
                No email on file — only the in-app message will send.
              </p>
            )}

            <Button
              onClick={handleRequestReview}
              disabled={requestingReview}
              className="bg-[#6E0114] hover:bg-[#580110] text-[#FFFFF3]"
            >
              {requestingReview ? (
                <Loader2 className="h-4 w-4 mr-2 animate-spin" />
              ) : (
                <Star className="h-4 w-4 mr-2" />
              )}
              Request Review
            </Button>

            {reviewRequestResult && (
              <p
                className={`mt-3 text-sm ${
                  reviewRequestResult.ok ? 'text-green-700' : 'text-red-600'
                }`}
              >
                {reviewRequestResult.message}
              </p>
            )}
          </>
        )}
      </div>

      {/* Store Credit */}
      <div className="mb-6 bg-[#FFFFF3] rounded-lg border border-gray-200 p-6">
        <div className="flex items-center gap-3 mb-4 flex-wrap">
          <DollarSign className="h-5 w-5 text-green-600" />
          <h2 className="text-lg font-semibold text-[#020E1C]">Store Credit</h2>
          {editingCredit ? (
            <>
              <span className="text-gray-400">$</span>
              <Input
                type="number"
                min="0"
                step="0.01"
                value={editCreditValue}
                onChange={(e) => setEditCreditValue(e.target.value)}
                className="w-32 h-8 text-base"
                autoFocus
              />
              <Button
                onClick={handleSaveCredit}
                disabled={savingCredit}
                className="h-8 px-3 bg-[#6E0114] hover:bg-[#580110] text-[#FFFFF3]"
              >
                {savingCredit ? <Loader2 className="h-3 w-3 animate-spin" /> : <Check className="h-3 w-3" />}
              </Button>
              <Button
                onClick={() => setEditingCredit(false)}
                disabled={savingCredit}
                variant="outline"
                className="h-8 px-3"
              >
                <X className="h-3 w-3" />
              </Button>
            </>
          ) : (
            <>
              <span className="ml-1 text-2xl font-bold text-green-600">
                {storeCredit === null ? '...' : `$${storeCredit.toFixed(2)}`}
              </span>
              <button
                onClick={() => { setEditCreditValue((storeCredit ?? 0).toFixed(2)); setEditingCredit(true); }}
                className="text-gray-400 hover:text-gray-600 ml-1"
                title="Edit balance"
              >
                <Pencil className="h-4 w-4" />
              </button>
            </>
          )}
        </div>
        {storeCreditHistory.length === 0 ? (
          <p className="text-sm text-gray-400">No transactions</p>
        ) : (
          <ResponsiveTable
            label="Store credit history"
            columns={creditColumns}
            rows={storeCreditHistory}
            rowKey={(_, i) => String(i)}
            rowClassName={() => 'border-b border-gray-100 last:border-0'}
            headerRowClassName="border-b border-gray-200 text-left text-gray-500"
            thClassName="pb-2 pr-4 font-medium"
            tdClassName="py-2 pr-4"
          />
        )}
      </div>

      {/* Activity Log */}
      <div className="mb-6 bg-[#FFFFF3] rounded-lg border border-gray-200 p-6">
        <div className="flex items-center justify-between mb-4 gap-2 flex-wrap">
          <h2 className="text-lg font-semibold text-[#020E1C] flex items-center gap-2">
            <Activity className="h-5 w-5" />
            Activity Log
            <span className="text-sm font-normal text-gray-500">
              ({activity.length}{activity.length === 100 ? '+' : ''})
            </span>
          </h2>
          <Link
            href={`/admin/other-tools?tab=activity&user=${userId}`}
            className="text-sm text-[#6E0114] hover:underline whitespace-nowrap"
          >
            View in activity log →
          </Link>
        </div>

        {loadingActivity ? (
          <div className="flex justify-center py-8">
            <Loader2 className="h-6 w-6 animate-spin text-gray-400" />
          </div>
        ) : activity.length === 0 ? (
          <div className="text-center py-8">
            <Activity className="h-12 w-12 mx-auto text-gray-300 mb-3" />
            <p className="text-gray-500">No activity recorded yet</p>
          </div>
        ) : (
          <ul className="space-y-1 max-h-96 overflow-y-auto">
            {activity.map((entry) => (
              <li
                key={entry.id}
                className="flex items-start sm:items-center gap-3 py-2 border-b border-gray-100 last:border-0"
              >
                <span className="shrink-0 mt-0.5 sm:mt-0"><ActivityIcon type={entry.type} /></span>
                <div className="flex-1 min-w-0 flex flex-col sm:flex-row sm:items-center sm:gap-3">
                  {entry.listingId ? (
                    <Link
                      href={`/listing/${entry.listingId}`}
                      className="sm:flex-1 text-sm text-[#020E1C] hover:text-[#6E0114] hover:underline"
                    >
                      {entry.description}
                    </Link>
                  ) : (
                    <span className="sm:flex-1 text-sm text-[#020E1C]">{entry.description}</span>
                  )}
                  <span className="shrink-0 text-xs text-gray-500 whitespace-nowrap">
                    {formatDate(entry.createdAt)}
                  </span>
                </div>
              </li>
            ))}
          </ul>
        )}
      </div>

      <div className="grid grid-cols-1 lg:grid-cols-2 gap-6">
        {/* User Info Card */}
        <div className="bg-[#FFFFF3] rounded-lg border border-gray-200 p-6">
          <h2 className="text-lg font-semibold text-[#020E1C] flex items-center gap-2 mb-4">
            <User className="h-5 w-5" />
            User Information
          </h2>

          <div className="space-y-4">
            {/* Full Name */}
            <div>
              <label className="block text-sm font-medium text-gray-600 mb-1">Full Name</label>
              {editing ? (
                <Input
                  value={editFullName}
                  onChange={(e) => setEditFullName(e.target.value)}
                  placeholder="Full name"
                />
              ) : (
                <p className="text-[#020E1C]">{user.fullName}</p>
              )}
            </div>

            {/* Email */}
            <div>
              <label className="block text-sm font-medium text-gray-600 mb-1">Email</label>
              {editing ? (
                <Input
                  value={editEmail}
                  onChange={(e) => setEditEmail(e.target.value)}
                  placeholder="Email address"
                  type="email"
                />
              ) : (
                <div className="flex items-center gap-2">
                  <Mail className="h-4 w-4 text-gray-400" />
                  <p className="text-[#020E1C]">{user.email || <span className="italic text-gray-500">No email</span>}</p>
                </div>
              )}
            </div>

            {/* User ID */}
            <div>
              <label className="block text-sm font-medium text-gray-600 mb-1">User ID</label>
              <div className="flex items-center gap-2">
                <code className="text-sm text-gray-700 bg-gray-100 px-2 py-1 rounded">{user.id}</code>
                <button onClick={() => copyToClipboard(user.id)} className="text-gray-400 hover:text-gray-600">
                  <Copy className="h-4 w-4" />
                </button>
              </div>
            </div>

            {/* Created */}
            <div>
              <label className="block text-sm font-medium text-gray-600 mb-1">Created</label>
              <div className="flex items-center gap-2">
                <Calendar className="h-4 w-4 text-gray-400" />
                <p className="text-[#020E1C]">{formatDate(user.createdAt)}</p>
              </div>
            </div>

            {/* Status Badges */}
            <div>
              <label className="block text-sm font-medium text-gray-600 mb-2">Status</label>
              {editing ? (
                <div className="space-y-2">
                  <label className="flex items-center gap-2">
                    <input
                      type="checkbox"
                      checked={editIsAdmin}
                      onChange={(e) => setEditIsAdmin(e.target.checked)}
                      className="rounded border-gray-300"
                    />
                    <span className="text-sm text-gray-700">Admin</span>
                  </label>
                  <label className="flex items-center gap-2">
                    <input
                      type="checkbox"
                      checked={editIsSeller}
                      onChange={(e) => setEditIsSeller(e.target.checked)}
                      className="rounded border-gray-300"
                    />
                    <span className="text-sm text-gray-700">
                      Seller
                      <span className="text-gray-500"> (can list their own Reverb guitars on the site)</span>
                    </span>
                  </label>
                  <label className="flex items-center gap-2">
                    <input
                      type="checkbox"
                      checked={editEmailVerified}
                      onChange={(e) => setEditEmailVerified(e.target.checked)}
                      className="rounded border-gray-300"
                    />
                    <span className="text-sm text-gray-700">Email Verified</span>
                  </label>
                </div>
              ) : (
                <div className="flex flex-wrap gap-2">
                  {user.isAdmin && (
                    <span className="inline-flex items-center gap-1 px-2 py-1 bg-red-100 text-red-800 rounded-full text-sm font-medium">
                      <ShieldCheck className="h-4 w-4" />
                      Admin
                    </span>
                  )}
                  {user.isSeller && (
                    <span className="inline-flex items-center gap-1 px-2 py-1 bg-blue-100 text-blue-800 rounded-full text-sm font-medium">
                      Seller
                    </span>
                  )}
                  {user.isGuest && (
                    <span className="inline-flex items-center gap-1 px-2 py-1 bg-gray-100 text-gray-600 rounded-full text-sm font-medium">
                      <UserX className="h-4 w-4" />
                      Guest
                    </span>
                  )}
                  {!user.isGuest && user.emailVerified && (
                    <span className="inline-flex items-center gap-1 px-2 py-1 bg-green-100 text-green-700 rounded-full text-sm font-medium">
                      <Mail className="h-4 w-4" />
                      Email Verified
                    </span>
                  )}
                  {!user.isGuest && !user.emailVerified && (
                    <span className="inline-flex items-center gap-1 px-2 py-1 bg-yellow-100 text-yellow-700 rounded-full text-sm font-medium">
                      <Mail className="h-4 w-4" />
                      Email Unverified
                    </span>
                  )}
                </div>
              )}
            </div>
          </div>
        </div>

        {/* Shipping Address Card */}
        <div className="bg-[#FFFFF3] rounded-lg border border-gray-200 p-6">
          <h2 className="text-lg font-semibold text-[#020E1C] flex items-center gap-2 mb-4">
            <MapPin className="h-5 w-5" />
            Shipping Address
          </h2>

          {editing ? (
            <div className="space-y-3">
              <div>
                <label className="block text-sm font-medium text-gray-600 mb-1">Full Name</label>
                <Input
                  value={editShippingFullName}
                  onChange={(e) => setEditShippingFullName(e.target.value)}
                  placeholder="Full name for shipping"
                />
              </div>
              <div>
                <label className="block text-sm font-medium text-gray-600 mb-1">Address Line 1</label>
                <Input
                  value={editShippingLine1}
                  onChange={(e) => setEditShippingLine1(e.target.value)}
                  placeholder="Street address"
                />
              </div>
              <div>
                <label className="block text-sm font-medium text-gray-600 mb-1">Address Line 2</label>
                <Input
                  value={editShippingLine2}
                  onChange={(e) => setEditShippingLine2(e.target.value)}
                  placeholder="Apt, suite, unit (optional)"
                />
              </div>
              <div className="grid grid-cols-2 gap-3">
                <div>
                  <label className="block text-sm font-medium text-gray-600 mb-1">City</label>
                  <Input
                    value={editShippingCity}
                    onChange={(e) => setEditShippingCity(e.target.value)}
                    placeholder="City"
                  />
                </div>
                <div>
                  <label className="block text-sm font-medium text-gray-600 mb-1">State</label>
                  <Input
                    value={editShippingState}
                    onChange={(e) => setEditShippingState(e.target.value)}
                    placeholder="State"
                  />
                </div>
              </div>
              <div className="grid grid-cols-2 gap-3">
                <div>
                  <label className="block text-sm font-medium text-gray-600 mb-1">Postal Code</label>
                  <Input
                    value={editShippingPostalCode}
                    onChange={(e) => setEditShippingPostalCode(e.target.value)}
                    placeholder="ZIP / Postal code"
                  />
                </div>
                <div>
                  <label className="block text-sm font-medium text-gray-600 mb-1">Country</label>
                  <Input
                    value={editShippingCountry}
                    onChange={(e) => setEditShippingCountry(e.target.value)}
                    placeholder="Country"
                  />
                </div>
              </div>
            </div>
          ) : user.shippingAddress ? (
            <div>
              <div className="text-[#020E1C] mb-4">
                <p className="font-medium">{user.shippingAddress.fullName}</p>
                <p>{user.shippingAddress.line1}</p>
                {user.shippingAddress.line2 && <p>{user.shippingAddress.line2}</p>}
                <p>
                  {user.shippingAddress.city}, {user.shippingAddress.state} {user.shippingAddress.postalCode}
                </p>
                <p>{user.shippingAddress.country}</p>
              </div>
              <div className="flex flex-col gap-2 sm:flex-row">
                <Button
                  variant="outline"
                  size="sm"
                  onClick={copyFullAddress}
                  className="w-full sm:flex-1"
                >
                  {copiedAddress ? (
                    <>
                      <Check className="h-4 w-4 mr-2 text-green-500" />
                      Copied!
                    </>
                  ) : (
                    <>
                      <Copy className="h-4 w-4 mr-2" />
                      Copy Full Address
                    </>
                  )}
                </Button>
                {/* Pirate Ship's single-label form, to paste the copied address into. */}
                <a
                  href="https://ship.pirateship.com/ship/single"
                  target="_blank"
                  rel="noopener noreferrer"
                  className="sm:flex-1"
                >
                  <Button variant="outline" size="sm" className="w-full">
                    <ExternalLink className="h-4 w-4 mr-2" />
                    Pirate Ship Label
                  </Button>
                </a>
              </div>
            </div>
          ) : (
            <p className="text-gray-500 italic">No shipping address saved</p>
          )}
        </div>
      </div>

      {/* Orders Section */}
      <div className="mt-6 bg-[#FFFFF3] rounded-lg border border-gray-200 p-6">
        <h2 className="text-lg font-semibold text-[#020E1C] flex items-center gap-2 mb-4">
          <Receipt className="h-5 w-5" />
          Order History
          <span className="text-sm font-normal text-gray-500">({orders.length} orders)</span>
        </h2>

        {loadingOrders ? (
          <div className="flex justify-center py-8">
            <Loader2 className="h-6 w-6 animate-spin text-gray-400" />
          </div>
        ) : orders.length === 0 ? (
          <div className="text-center py-8">
            <Package className="h-12 w-12 mx-auto text-gray-300 mb-3" />
            <p className="text-gray-500">No orders yet</p>
          </div>
        ) : (
          <ResponsiveTable
            label="Order history"
            columns={orderColumns}
            rows={orders}
            rowKey={(order) => order.id}
            rowClassName={() => 'border-b border-gray-100 hover:bg-gray-50'}
            headerRowClassName="border-b border-gray-200"
          />
        )}
      </div>
    </div>
  );
}
