export interface ExtraExpense {
  id: string;
  date: string;
  category: string;
  description?: string | null;
  cost: number;
  receiptCount?: number;
  createdAt: string;
}

export interface CreateExtraExpenseRequest {
  date: string;
  category: string;
  description?: string;
  cost: number;
}
