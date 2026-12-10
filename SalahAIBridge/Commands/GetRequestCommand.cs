using System.Text.Json;
using System.Threading.Tasks;

namespace SalahAIBridge.Commands
{
    /// <summary>
    /// <c>get_request</c> — params <c>{ clear? }</c> → <c>{ pending, kind, text,
    /// created_at }</c>. Returns what the user last did from the ribbon (<c>kind</c>: publish | web_app |
    /// dashboard | deploy; <c>text</c>: a JSON document with the item ids, folders and addresses) so the
    /// agent can carry on from it. Pass <c>{"clear": true}</c> to consume it. No project access -> no QueuedTask.
    /// </summary>
    public sealed class GetRequestCommand : ICommand
    {
        public Task<object> ExecuteAsync(JsonElement @params)
        {
            object data = AppRequest.Snapshot(ParamUtil.GetBool(@params, "clear"));
            return Task.FromResult(data);
        }
    }
}
