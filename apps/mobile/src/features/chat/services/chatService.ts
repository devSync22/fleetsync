import type { ChatService } from '../types';

import { apiChatService } from './apiChatService';

/** The chat connection used by the app: the FleetSync API and its SignalR hub. Tests swap in `mockChatService`. */
export const chatService: ChatService = apiChatService;
