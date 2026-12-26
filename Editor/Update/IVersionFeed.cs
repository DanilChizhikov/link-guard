using System.Threading;
using System.Threading.Tasks;

namespace DTech.LinkGuard.Editor.Update
{
    internal interface IVersionFeed
    {
        Task<UpdateTarget> FetchLatestAsync(CancellationToken cancellationToken);
    }
}
