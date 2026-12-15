import React from 'react';
import { Sparkles } from 'lucide-react';
import { useChatStore } from '../store';

/** Empty-state cards with one-click starter prompts. */
export const ChatWelcome: React.FC<{ setPrompt: (prompt: string) => void }> = ({ setPrompt }) => {
  const chat = useChatStore.getState();

  return (
    <div className="chat-welcome-wrap">
      <div
        style={{
          width: 42,
          height: 42,
          borderRadius: 13,
          background: 'rgba(10, 132, 255, 0.14)',
          border: '1px solid rgba(10, 132, 255, 0.28)',
          display: 'flex',
          alignItems: 'center',
          justifyContent: 'center'
        }}
      >
        <Sparkles size={20} color="#0a84ff" />
      </div>
      <div style={{ fontSize: 14, fontWeight: 600, color: '#f5f5f7' }}>Bugün ne inşa edelim?</div>
      <div className="chat-welcome-grid">
        <button
          className="chat-quick-card"
          onClick={() => {
            chat.setSelectedModeId('plan');
            setPrompt('Projeyi incele, mimariyi analiz et ve adım adım geliştirme planı çıkar.');
          }}
        >
          <span style={{ fontSize: 12, fontWeight: 600, color: '#e5e5ea' }}>Projeyi Planla</span>
          <span style={{ fontSize: 11, color: '#8e8e93' }}>Plan modunda mimari yol haritası çıkar</span>
        </button>
        <button
          className="chat-quick-card"
          onClick={() => {
            chat.setSelectedModeId('agent');
            chat.sendMessage(
              'Projeyi derleyip test et, bulduğun tüm hataları düzelt ve çalıştığını doğrula.',
              [],
              'agent'
            );
          }}
        >
          <span style={{ fontSize: 12, fontWeight: 600, color: '#e5e5ea' }}>Hataları Bul &amp; Çöz</span>
          <span style={{ fontSize: 11, color: '#8e8e93' }}>Build/test çalıştırıp hataları otomatik onar</span>
        </button>
        <button
          className="chat-quick-card"
          onClick={() => {
            chat.setSelectedModeId('agent');
            setPrompt('Yeni bir özellik ekle: ');
          }}
        >
          <span style={{ fontSize: 12, fontWeight: 600, color: '#e5e5ea' }}>Kod / UI Geliştir</span>
          <span style={{ fontSize: 11, color: '#8e8e93' }}>Dosyaları doğrudan projeye yazdır</span>
        </button>
        <button
          className="chat-quick-card"
          onClick={() => {
            chat.setSelectedModeId('ask');
            chat.sendMessage('@Git değişikliklerini incele, olası bug ve iyileştirme noktalarını özetle.', [], 'ask');
          }}
        >
          <span style={{ fontSize: 12, fontWeight: 600, color: '#e5e5ea' }}>@Git Kod İnceleme</span>
          <span style={{ fontSize: 11, color: '#8e8e93' }}>Değişiklikleri hızlıca gözden geçir</span>
        </button>
      </div>
    </div>
  );
};
