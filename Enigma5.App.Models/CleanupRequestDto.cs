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

// Confirms the pulled messages up to SupId: all of them, or, when Uuids is given, only those with one of the uuids
// (the network bridge: the messages the other side has taken).
[method: JsonConstructor]
public class CleanupRequestDto(long? supId = null, List<string?>? uuids = null) : IValidatable
{
    public long? SupId { get; private set; } = supId;

    public List<string?>? Uuids { get; private set; } = uuids;

    public HashSet<ErrorDto> Validate()
    {
        var errors = new HashSet<ErrorDto>();
        if (SupId is null)
        {
            errors.AddError(ValidationErrorsDto.NULL_REQUIRED_PROPERTIES, nameof(SupId));
        }
        else if (SupId < 0)
        {
            errors.AddError(ValidationErrorsDto.INVALID_VALUE_FOR_PROPERTY, nameof(SupId));
        }

        if (Uuids is null)
        {
            return errors;
        }
        if (Uuids.Count == 0 || Uuids.Count > Constants.MessagesPageSize)
        {
            errors.AddError(ValidationErrorsDto.INVALID_VALUE_FOR_PROPERTY, nameof(Uuids));
        }
        else if (!Uuids.All(uuid => uuid.IsValidGuid()))
        {
            errors.AddError(ValidationErrorsDto.PROPERTIES_NOT_IN_CORRECT_FORMAT, nameof(Uuids));
        }
        // Compared in the form the node stores, as for RoutingRequest2Dto.
        else if (Uuids.Select(uuid => uuid.NormalizeGuid()).Distinct().Count() != Uuids.Count)
        {
            errors.AddError(ValidationErrorsDto.DUPLICATE_UUIDS, nameof(Uuids));
        }
        return errors;
    }
}
