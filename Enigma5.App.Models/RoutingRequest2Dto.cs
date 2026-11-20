/*
    Aenigma - Federated messaging system
    Copyright © 2023-2026 Romulus-Emanuel Ruja <romulus.ruja@aenigma.ro>

    This file is part of Aenigma project.

    Aenigma is free software: you can redistribute it and/or modify
    it under the terms of the GNU General Public License as published by
    the Free Software Foundation, either version 3 of the License, or
    (at your option) any later version.

    Aenigma is distributed in the hope that it will be useful,
    but WITHOUT ANY WARRANTY; without even the implied warranty of
    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    GNU General Public License for more details.

    You should have received a copy of the GNU General Public License
    along with Aenigma.  If not, see <https://www.gnu.org/licenses/>.
*/

using System.Text.Json.Serialization;
using Enigma5.App.Common;
using Enigma5.App.Common.Extensions;
using Enigma5.App.Models.Contracts;
using Enigma5.App.Models.Extensions;

namespace Enigma5.App.Models;

// Several messages for RouteMessage2, each with its own uuid, so that also a batch can be repeated safely.
[method: JsonConstructor]
public class RoutingRequest2Dto(List<RoutingMessageDto?>? messages = null) : IValidatable
{
    public List<RoutingMessageDto?>? Messages { get; private set; } = messages;

    public HashSet<ErrorDto> Validate()
    {
        var errors = new HashSet<ErrorDto>();
        if (Messages is null || Messages.Count == 0 || Messages.Any(message => message?.Payload is null))
        {
            errors.AddError(ValidationErrorsDto.NULL_REQUIRED_PROPERTIES, nameof(Messages));
            return errors;
        }
        if (Messages.Count > Constants.MessagesPageSize)
        {
            errors.AddError(ValidationErrorsDto.TOO_MANY_PAYLOADS, nameof(Messages));
        }
        else if (Messages.Any(message => message!.Payload!.Length > Constants.MaxOnionSize))
        {
            errors.AddError(ValidationErrorsDto.PAYLOAD_TOO_LARGE, nameof(Messages));
        }
        else if (!Messages.All(message => message!.Payload.IsValidBase64()))
        {
            errors.AddError(ValidationErrorsDto.PROPERTIES_NOT_IN_CORRECT_FORMAT, nameof(Messages));
        }

        var uuids = Messages.Select(message => message!.Uuid).Where(uuid => uuid is not null).ToList();
        if (!uuids.All(uuid => uuid.IsValidGuid()))
        {
            errors.AddError(ValidationErrorsDto.PROPERTIES_NOT_IN_CORRECT_FORMAT, nameof(RoutingMessageDto.Uuid));
        }
        // Compared in the form the node stores, so that the same uuid in other letter cases counts as the same.
        else if (uuids.Select(uuid => uuid.NormalizeGuid()).Distinct().Count() != uuids.Count)
        {
            errors.AddError(ValidationErrorsDto.DUPLICATE_UUIDS, nameof(RoutingMessageDto.Uuid));
        }
        return errors;
    }
}
