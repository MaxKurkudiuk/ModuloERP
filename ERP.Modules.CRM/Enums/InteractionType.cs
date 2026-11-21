namespace ERP.Modules.CRM.Enums;

/// <summary>Kind of a logged customer interaction. Interactions are append-only.</summary>
public enum InteractionType
{
    Call,      // Дзвінок
    Email,     // Лист
    Meeting,   // Зустріч
    Note,      // Нотатка
    Complaint  // Скарга
}
