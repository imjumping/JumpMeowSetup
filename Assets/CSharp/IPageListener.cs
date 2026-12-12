public interface IPageListener
{
    // 当 pages 变化时被调用，参数为新页码
    void OnPageChanged(int newPage);
}