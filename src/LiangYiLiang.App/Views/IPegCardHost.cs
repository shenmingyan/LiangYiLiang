using System.Windows;

namespace LiangYiLiang.App.Views;

public interface IPegCardHost
{
    void RequestCopy(PegCard card);
    void RequestOpen(PegCard card);
    void RequestDiscard(PegCard card);
    void RequestAnnotate(PegCard card);
    void RequestEditText(PegCard card);
    void RequestContextMenu(PegCard card);
    void CardPressedChanged(PegCard card, bool pressed);
    DragDropEffects StartCardDrag(PegCard card);
    void CardDragFinished(PegCard card, DragDropEffects effect);
    void CardHoverChanged(PegCard card, bool hovered);
}
