#region Related components
using System;
using System.Linq;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using System.Dynamic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using net.vieapps.Components.Utility;
using net.vieapps.Components.Security;
using net.vieapps.Components.Repository;
#endregion

namespace net.vieapps.Services.Portals
{
	public static class ContentTypeProcessor
	{
		internal static ConcurrentDictionary<string, ContentType> ContentTypes { get; } = new ConcurrentDictionary<string, ContentType>(StringComparer.OrdinalIgnoreCase);

		internal static ConcurrentDictionary<AliasKey, ContentType> ContentTypesByObjectAlias { get; } = new ConcurrentDictionary<AliasKey, ContentType>();

		internal static HashSet<string> ExtraProperties { get; } = "Notifications,Trackings,EmailSettings,WebHookNotifications,WebHookAdapters,SubTitleFormula".ToHashSet();

		public static ContentType CreateContentType(this ExpandoObject data, string excluded = null, Action<ContentType> onCompleted = null)
			=> ContentType.CreateInstance(data, excluded, contentType =>
			{
				contentType.NormalizeExtras();
				onCompleted?.Invoke(contentType);
			});

		public static ContentType Update(this ContentType contentType, ExpandoObject data, string excluded = null, Action<ContentType> onCompleted = null)
			=> contentType.Fill(data, excluded, "Description,SubTitleFormula,RepositoryEntityID,DesktopID,ObjectAlias", _ =>
			{
				contentType.NormalizeExtras();
				onCompleted?.Invoke(contentType);
			});

		internal static ContentType Set(this ContentType contentType, bool updateCache = false, string oldObjectAlias = null)
		{
			if (contentType != null && !string.IsNullOrWhiteSpace(contentType.ID) && !string.IsNullOrWhiteSpace(contentType.Title))
			{
				ContentTypeProcessor.ContentTypes[contentType.ID] = contentType;
				contentType.EntityDefinition?.Register(contentType);

				if (updateCache)
					Utility.Cache.SetAsync(contentType).Execute();

				ContentTypeProcessor.ContentTypesByObjectAlias[contentType.GetObjectAliasKey(contentType.ContentTypeDefinition.GetObjectName(true))] = contentType;
				ContentTypeProcessor.ContentTypesByObjectAlias[contentType.GetObjectAliasKey(contentType.ContentTypeDefinition.GetObjectName(false))] = contentType;

				if (!string.IsNullOrWhiteSpace(contentType.ObjectAlias))
					ContentTypeProcessor.ContentTypesByObjectAlias[contentType.GetObjectAliasKey(contentType.ObjectAlias)] = contentType;

				if (!string.IsNullOrEmpty(oldObjectAlias) && !oldObjectAlias.IsEquals(contentType.ObjectAlias))
					ContentTypeProcessor.ContentTypesByObjectAlias.Remove(contentType.GetObjectAliasKey(oldObjectAlias));
			}
			return contentType;
		}

		internal static async Task<ContentType> SetAsync(this ContentType contentType, bool updateCache = false, string oldObjectAlias = null, CancellationToken cancellationToken = default)
		{
			contentType?.Set(false, oldObjectAlias);
			await (updateCache && contentType != null && !string.IsNullOrWhiteSpace(contentType.ID) && !string.IsNullOrWhiteSpace(contentType.Title) ? Utility.Cache.SetAsync(contentType, cancellationToken) : Task.CompletedTask).ConfigureAwait(false);
			return contentType;
		}

		internal static ContentType Remove(this ContentType contentType)
			=> (contentType?.ID ?? "").RemoveContentType();

		internal static ContentType RemoveContentType(this string id)
		{
			if (!string.IsNullOrWhiteSpace(id) && ContentTypeProcessor.ContentTypes.TryRemove(id, out var contentType) && contentType != null)
			{
				contentType.EntityDefinition?.Unregister(contentType);
				if (!string.IsNullOrWhiteSpace(contentType.ObjectAlias))
					ContentTypeProcessor.ContentTypesByObjectAlias.Remove(contentType.GetObjectAliasKey(contentType.ObjectAlias));
				return contentType;
			}
			return null;
		}

		public static ContentType GetContentTypeByID(this string id, bool force = false, bool fetchRepository = true)
			=> string.IsNullOrWhiteSpace(id)
				? null
				: !force && ContentTypeProcessor.ContentTypes.TryGetValue(id, out var contentType)
					? contentType
					: fetchRepository && !string.IsNullOrWhiteSpace(id) ? ContentType.Get(id, Utility.IsCacheAvailable())?.Set() : null;

		public static async Task<ContentType> GetContentTypeByIDAsync(this string id, CancellationToken cancellationToken = default, bool force = false)
			=> (id ?? "").GetContentTypeByID(force, false) ?? (await ContentType.GetAsync(id, cancellationToken, Utility.IsCacheAvailable()).ConfigureAwait(false))?.Set();

		public static IFilterBy<ContentType> GetContentTypesFilter(string systemID, string repositoryID = null, string definitionID = null)
		{
			var filter = Filters<ContentType>.And(Filters<ContentType>.Equals("SystemID", systemID));
			if (!string.IsNullOrWhiteSpace(repositoryID))
				filter.Add(Filters<ContentType>.Equals("RepositoryID", repositoryID));
			if (!string.IsNullOrWhiteSpace(definitionID))
				filter.Add(Filters<ContentType>.Equals("ContentTypeDefinitionID", definitionID));
			return filter;
		}

		internal static async Task<ContentType> RefreshAsync(this ContentType contentType, CancellationToken cancellationToken, bool sendCommunicatingMessage = true)
		{
			await Utility.Cache.RemoveAsync(contentType, cancellationToken).ConfigureAwait(false);
			contentType = await (contentType.Remove() ?? contentType).ID.GetContentTypeByIDAsync(cancellationToken, true).ConfigureAwait(false);

			if (sendCommunicatingMessage)
				new CommunicateMessage(ServiceBase.ServiceComponent.ServiceName)
				{
					Type = $"{contentType.GetObjectName()}#Update",
					Data = contentType.ToJson(),
					ExcludedNodeID = Utility.NodeID
				}.Send();

			return contentType.Set(false);
		}

		public static List<ContentType> FindContentTypes(this string systemID, string repositoryID = null, string definitionID = null, bool updateCache = true)
		{
			if (string.IsNullOrWhiteSpace(systemID))
				return [];

			var filter = ContentTypeProcessor.GetContentTypesFilter(systemID, repositoryID, definitionID);
			var sort = Sorts<ContentType>.Ascending("Title");
			var contentTypes = ContentType.Find(filter, sort, 0, 1, Utility.IsCacheAvailable(), Extensions.GetCacheKey(filter, sort, 0, 1));
			contentTypes.ForEach(contentType =>
			{
				if (contentType.ID.GetContentTypeByID(false, false) == null)
					contentType.Set(updateCache);
			});

			return contentTypes;
		}

		public static async Task<List<ContentType>> FindContentTypesAsync(this string systemID, string repositoryID = null, string definitionID = null, CancellationToken cancellationToken = default, bool updateCache = true)
		{
			if (string.IsNullOrWhiteSpace(systemID))
				return [];
			var filter = ContentTypeProcessor.GetContentTypesFilter(systemID, repositoryID, definitionID);
			var sort = Sorts<ContentType>.Ascending("Title");
			var contentTypes = await ContentType.FindAsync(filter, sort, 0, 1, Utility.IsCacheAvailable(), Extensions.GetCacheKey(filter, sort, 0, 1), cancellationToken).ConfigureAwait(false);
			contentTypes = contentTypes.Where(contentType => !string.IsNullOrWhiteSpace(contentType?.ID)).ToList();
			await contentTypes.ForEachAsync(contentType => contentType.ID.GetContentTypeByID(false, false) == null ? contentType.SetAsync(updateCache, null, cancellationToken) : Task.CompletedTask).ConfigureAwait(false);
			return contentTypes;
		}

		internal static Task ProcessInterCommunicateMessageOfContentTypeAsync(this CommunicateMessage message, CancellationToken cancellationToken = default)
		{
			if (message.Type.IsEndsWith("#Create") || message.Type.IsEndsWith("#Update"))
				message.Data.ToExpandoObject().CreateContentType().Set();
			else if (message.Type.IsEndsWith("#Delete"))
				message.Data.ToExpandoObject().CreateContentType().Remove();
			return Task.CompletedTask;
		}

		internal static async Task ClearRelatedCacheAsync(this ContentType contentType, bool clearObjectCache, bool clearDataCache, bool clearHtmlCache, bool doRefresh, string correlationID, CancellationToken cancellationToken)
		{
			var (workingCacheKeys, objectCacheKeys, dataCacheKeys, htmlCacheKeys) = await contentType.GetCacheKeysAsync(clearObjectCache, clearDataCache, clearHtmlCache, cancellationToken).ConfigureAwait(false);
			var cacheKeys = workingCacheKeys.Concat(clearObjectCache ? objectCacheKeys : []).Concat(clearDataCache ? dataCacheKeys : []).Concat(clearHtmlCache ? htmlCacheKeys : []).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
			await Task.WhenAll
			(
				Utility.Cache.RemoveAsync(cacheKeys, cancellationToken),
				Utility.IsCacheLogEnabled
					? Utility.WriteLogAsync(correlationID, $"Clear related cache of a content-type [{contentType.Title} - ID: {contentType.ID} - Total: {cacheKeys.Count():###,###,##0}]", "Caches")
					: Task.CompletedTask
			).ConfigureAwait(false);
			contentType.PurgeCDNCacheAsync(doRefresh, correlationID, false, Utility.CancellationToken).Execute();
		}

		internal static Task ClearCacheAsync(this ContentType contentType, CancellationToken cancellationToken = default, string correlationID = null, bool clearObjectsCache = true, bool clearDataCache = true, bool clearHtmlCache = true, bool doRefresh = true)
			=> Task.WhenAll
			(
				contentType.ClearRelatedCacheAsync(clearObjectsCache, clearDataCache, clearHtmlCache, doRefresh, correlationID, cancellationToken),
				Utility.Cache.RemoveAsync(contentType.Remove(), cancellationToken),
				new CommunicateMessage(Utility.ServiceName)
				{
					Type = $"{contentType.GetObjectName()}#Delete",
					Data = contentType.ToJson(),
					ExcludedNodeID = Utility.NodeID
				}.SendAsync(),
				Utility.IsCacheLogEnabled
					? Utility.WriteLogAsync(correlationID, $"Clear cache of a content-type [{contentType.Title} - ID: {contentType.ID}]", "Caches")
					: Task.CompletedTask
			);

		internal static async Task<JObject> SearchContentTypesAsync(this RequestInfo requestInfo, bool isSystemAdministrator, CancellationToken cancellationToken)
		{
			// prepare
			var request = requestInfo.GetRequestExpando();

			var query = request.Get<string>("FilterBy.Query");
			var filter = request.Get<ExpandoObject>("FilterBy")?.ToFilterBy<ContentType>() ?? Filters<ContentType>.And();
			var sort = string.IsNullOrWhiteSpace(query) ? request.Get<ExpandoObject>("SortBy")?.ToSortBy<ContentType>() ?? Sorts<ContentType>.Ascending("Title") : null;

			var pagination = request.Get<ExpandoObject>("Pagination")?.GetPagination() ?? (-1, 0, 20, 1);
			var pageSize = pagination.PageSize;
			var pageNumber = pagination.PageNumber;

			// check permission
			var gotRights = isSystemAdministrator;
			if (!gotRights)
			{
				// get organization
				var organizationID = filter.GetValue("SystemID") ?? requestInfo.GetParameter("SystemID") ?? requestInfo.GetParameter("x-system-id") ?? requestInfo.GetParameter("OrganizationID");
				var organization = await (organizationID ?? "").GetOrganizationByIDAsync(cancellationToken).ConfigureAwait(false);
				if (organization == null)
					throw new InformationInvalidException("The organization is invalid");

				var moduleID = filter.GetValue("RepositoryID") ?? requestInfo.GetParameter("RepositoryID") ?? requestInfo.GetParameter("x-module-id") ?? requestInfo.GetParameter("ModuleID");
				var module = await (moduleID ?? "").GetModuleByIDAsync(cancellationToken).ConfigureAwait(false);

				gotRights = requestInfo.Session.User.IsEditor(module?.WorkingPrivileges, null, organization);
				if (!gotRights)
					throw new AccessDeniedException();
			}

			// process cache
			var json = string.IsNullOrWhiteSpace(query) && Utility.IsCacheAvailable()
				? await Utility.Cache.GetAsync<string>(Extensions.GetCacheKeyOfObjectsJson(filter, sort, pageSize, pageNumber), cancellationToken).ConfigureAwait(false)
				: null;
			if (!string.IsNullOrWhiteSpace(json))
				return JObject.Parse(json);

			// prepare pagination
			var totalRecords = pagination.TotalRecords > -1 ? pagination.TotalRecords : -1;
			if (totalRecords < 0)
				totalRecords = string.IsNullOrWhiteSpace(query)
					? await ContentType.CountAsync(filter, Utility.IsCacheAvailable(), Extensions.GetCacheKeyOfTotalObjects(filter, sort), cancellationToken).ConfigureAwait(false)
					: await ContentType.CountAsync(query, filter, cancellationToken).ConfigureAwait(false);

			var totalPages = new Tuple<long, int>(totalRecords, pageSize).GetTotalPages();
			if (totalPages > 0 && pageNumber > totalPages)
				pageNumber = totalPages;

			// search
			var objects = totalRecords > 0
				? string.IsNullOrWhiteSpace(query)
					? await ContentType.FindAsync(filter, sort, pageSize, pageNumber, Utility.IsCacheAvailable(), Extensions.GetCacheKey(filter, sort, pageSize, pageNumber), cancellationToken).ConfigureAwait(false)
					: await ContentType.SearchAsync(query, filter, null, pageSize, pageNumber, cancellationToken).ConfigureAwait(false)
				: [];

			// build result
			var response = new JObject
			{
				{ "FilterBy", filter.ToClientJson(query) },
				{ "SortBy", sort?.ToClientJson() },
				{ "Pagination", (totalRecords, totalPages, pageSize, pageNumber).GetPagination() },
				{ "Objects", objects.Where(@object => @object != null).ToList().ToJsonArray() }
			};

			// update cache
			if (string.IsNullOrWhiteSpace(query))
				Utility.Cache.SetAsync(Extensions.GetCacheKeyOfObjectsJson(filter, sort, pageSize, pageNumber), response.ToString(Formatting.None), Utility.CancellationToken).Execute();

			// response
			return response;
		}

		static void Validate(this ContentType contentType, RequestInfo requestInfo = null)
		{
			contentType.Notifications?.WebHooks?.Validate(requestInfo, contentType);
			contentType.EntityDefinition?.ValidateExtendedPropertyDefinitions(contentType.ID);
			if (!string.IsNullOrWhiteSpace(contentType.SubTitleFormula) && contentType.SubTitleFormula.StartsWith("@"))
				try
				{
					contentType.SubTitleFormula.Evaluate(new JObject
					{
						["ID"] = "ID",
						["Title"] = "Title",
						["Body"] = new JObject { ["ID"] = "ID", ["Title"] = "Title" }
					}.ToExpandoObject());
				}
				catch (Exception ex)
				{
					throw new InformationInvalidException($"SubTitle => {ex.Message}", ex);
				}

			if (contentType.WebHookNotifications != null && contentType.WebHookNotifications.Any())
			{
				foreach (var webhook in contentType.WebHookNotifications)
					webhook?.Normalize().Validate(requestInfo, contentType);
				contentType.WebHookNotifications = contentType.WebHookNotifications.Normalize();
			}
			else
				contentType.WebHookNotifications = null;

			if (contentType.WebHookAdapters != null && contentType.WebHookAdapters.Any())
			{
				foreach (var kvp in contentType.WebHookAdapters)
					kvp.Value?.Validate(requestInfo, contentType);
				contentType.WebHookAdapters = contentType.WebHookAdapters.Normalize();
			}
			else
				contentType.WebHookAdapters = null;

			var objectAlias = string.IsNullOrWhiteSpace(contentType.ObjectAlias) ? null : (contentType.ObjectAlias.IsStartsWith("cms-") ? "" : "cms-") + contentType.ObjectAlias.NormalizeAlias();
			contentType.ObjectAlias = string.IsNullOrWhiteSpace(objectAlias) || (ContentTypeProcessor.ContentTypesByObjectAlias.TryGetValue(contentType.GetObjectAliasKey(objectAlias), out var cntType) && !contentType.ID.IsEquals(cntType?.ID))
				? null
				: objectAlias;
		}

		internal static List<Settings.WebHookNotification> Normalize(this List<Settings.WebHookNotification> webhooks)
		{
			webhooks = webhooks.Where(webhook => webhook != null && webhook.EndpointURLs != null && webhook.EndpointURLs.Any()).ToList();
			return webhooks.Any() ? webhooks : null;
		}

		internal static Dictionary<string, Settings.WebHookSetting> Normalize(this Dictionary<string, Settings.WebHookSetting> webhooks)
		{
			webhooks = webhooks.Where(kvp => kvp.Key.IsEquals("default"))
				.Concat(webhooks.Where(kvp => !kvp.Key.IsEquals("default")).OrderBy(kvp => kvp.Key))
				.Where(kvp => kvp.Value?.Normalize() != null)
				.ToDictionary(kvp => kvp.Key.NormalizeAlias(), kvp => kvp.Value);
			return webhooks.Any() ? webhooks : null;
		}

		internal static async Task<ContentType> CreateContentTypeAsync(this ExpandoObject data, string systemID, string userID, string excludedProperties = null, string serviceName = null, CancellationToken cancellationToken = default, string correlationID = null)
		{
			// prepare
			var contentType = data.CreateContentType(excludedProperties, obj =>
			{
				obj.ID = string.IsNullOrWhiteSpace(obj.ID) || !obj.ID.IsValidUUID() ? UtilityService.NewUUID : obj.ID;
				obj.SystemID = systemID;
				obj.Created = obj.LastModified = DateTime.Now;
				obj.CreatedID = obj.LastModifiedID = userID;
			});

			// validate
			contentType.Validate();

			// special: contact forms
			if (contentType.ContentTypeDefinitionID.IsEquals("B0000000000000000000000000000005"))
			{
				contentType.OriginalPrivileges = contentType.OriginalPrivileges ?? new Privileges
				{
					ContributiveRoles = [SystemRole.All.ToString()]
				};
				contentType.Notifications = contentType.Notifications ?? new Settings.Notifications
				{
					Events = [Components.Security.Action.Create.ToString()],
					Methods = ["Email"]
				};
			}

			// create new
			await ContentType.CreateAsync(contentType, cancellationToken).ConfigureAwait(false);
			await contentType.ClearRelatedCacheAsync(false, true, true, true, correlationID, cancellationToken).ConfigureAwait(false);

			// update instance/cache of module
			var module = contentType.Module;
			if (module._contentTypeIDs == null)
				await module.FindContentTypesAsync(cancellationToken).ConfigureAwait(false);
			else
			{
				module._contentTypeIDs.Add(contentType.ID);
				await module.SetAsync(true, cancellationToken).ConfigureAwait(false);
			}

			// send update messages
			var json = contentType.ToJson();
			var objectName = contentType.GetObjectName();
			new UpdateMessage
			{
				Type = $"{serviceName}#{objectName}#Create",
				Data = json,
				DeviceID = "*"
			}.Send();
			new CommunicateMessage(serviceName)
			{
				Type = $"{objectName}#Create",
				Data = json,
				ExcludedNodeID = Utility.NodeID
			}.Send();
			new UpdateMessage
			{
				Type = $"{serviceName}#{module.GetObjectName()}#Update",
				Data = module.ToJson(),
				DeviceID = "*"
			}.Send();
			new CommunicateMessage(serviceName)
			{
				Type = $"{module.GetObjectName()}#Update",
				Data = module.ToJson(),
				ExcludedNodeID = Utility.NodeID
			}.Send();

			// return the object
			return contentType.Set();
		}

		internal static Task<ContentType> CreateContentTypeAsync(this JObject data, string systemID, string userID, string excludedProperties = null, string serviceName = null, CancellationToken cancellationToken = default, string correlationID = null)
			=> data.ToExpandoObject().CreateContentTypeAsync(systemID, userID, excludedProperties, serviceName, cancellationToken, correlationID);

		internal static async Task<JObject> CreateContentTypeAsync(this RequestInfo requestInfo, bool isSystemAdministrator, CancellationToken cancellationToken)
		{
			// prepare
			var requestBody = requestInfo.GetBodyExpando();
			var organizationID = requestBody.Get<string>("SystemID") ?? requestInfo.GetParameter("SystemID") ?? requestInfo.GetParameter("x-system-id") ?? requestInfo.GetParameter("OrganizationID");
			var organization = await (organizationID ?? "").GetOrganizationByIDAsync(cancellationToken).ConfigureAwait(false);
			if (organization == null)
				throw new InformationInvalidException("The organization is invalid");

			var moduleID = requestBody.Get<string>("RepositoryID") ?? requestInfo.GetParameter("RepositoryID") ?? requestInfo.GetParameter("x-module-id") ?? requestInfo.GetParameter("ModuleID");
			var module = await (moduleID ?? "").GetModuleByIDAsync(cancellationToken).ConfigureAwait(false);

			// check permission
			var gotRights = isSystemAdministrator || requestInfo.Session.User.IsModerator(module?.WorkingPrivileges, null, organization);
			if (!gotRights)
				throw new AccessDeniedException();

			// create new
			var contentType = await requestBody.CreateContentTypeAsync(organization.ID, requestInfo.Session.User.ID, "SystemID,Privileges,Created,CreatedID,LastModified,LastModifiedID", requestInfo.ServiceName, cancellationToken, requestInfo.CorrelationID).ConfigureAwait(false);

			// send notification
			await contentType.SendNotificationAsync("Create", contentType.Organization.Notifications, ApprovalStatus.Published, ApprovalStatus.Published, requestInfo, cancellationToken).ConfigureAwait(false);

			// response
			return contentType.ToJson();
		}

		internal static async Task<JObject> GetContentTypeAsync(this RequestInfo requestInfo, bool isSystemAdministrator, CancellationToken cancellationToken)
		{
			// prepare
			var identity = requestInfo.GetObjectIdentity(true, true) ?? "";
			var contentType = await identity.GetContentTypeByIDAsync(cancellationToken).ConfigureAwait(false);
			if (contentType == null)
				throw new InformationNotFoundException();
			else if (contentType.Organization == null)
				throw new InformationInvalidException("The organization is invalid");

			// check permission
			var gotRights = isSystemAdministrator || requestInfo.Session.User.IsViewer(contentType.Module?.WorkingPrivileges, null, contentType.Organization);
			if (!gotRights)
				throw new AccessDeniedException();

			// refresh (clear cached and reload)
			var isRefresh = "refresh".IsEquals(requestInfo.GetObjectIdentity()) && requestInfo.Session.User.IsAuthenticated;
			if (isRefresh)
				await contentType.RefreshAsync(cancellationToken).ConfigureAwait(false);

			// response
			var versions = await contentType.FindVersionsAsync(cancellationToken, false).ConfigureAwait(false);
			var response = contentType.ToJson();
			new UpdateMessage
			{
				Type = $"{requestInfo.ServiceName}#{contentType.GetObjectName()}#Update",
				Data = response.UpdateVersions(versions),
				DeviceID = "*",
				ExcludedDeviceID = isRefresh ? "" : requestInfo.Session.DeviceID
			}.Send();
			return response;
		}

		internal static async Task<JObject> UpdateAsync(this ContentType contentType, RequestInfo requestInfo, CancellationToken cancellationToken, bool clearObjectsCache = false, string oldObjectAlias = null)
		{
			// update
			await ContentType.UpdateAsync(contentType, requestInfo.Session.User.ID, cancellationToken).ConfigureAwait(false);
			await contentType.ClearCacheAsync(cancellationToken, requestInfo.CorrelationID, clearObjectsCache, true, false, false).ConfigureAwait(false);

			// send notification
			await Task.WhenAll
			(
				contentType.SetAsync(true, oldObjectAlias, cancellationToken),
				contentType.SendNotificationAsync("Update", contentType.Organization.Notifications, ApprovalStatus.Published, ApprovalStatus.Published, requestInfo)
			).ConfigureAwait(false);

			// send update messages
			var versions = await contentType.FindVersionsAsync(cancellationToken, false).ConfigureAwait(false);
			var response = contentType.ToJson();
			var objectName = contentType.GetObjectName();
			new UpdateMessage
			{
				Type = $"{requestInfo.ServiceName}#{objectName}#Update",
				Data = response.UpdateVersions(versions),
				DeviceID = "*"
			}.Send();
			new CommunicateMessage(requestInfo.ServiceName)
			{
				Type = $"{objectName}#Update",
				Data = response,
				ExcludedNodeID = Utility.NodeID
			}.Send();
			return response;
		}

		internal static async Task<JObject> UpdateContentTypeAsync(this RequestInfo requestInfo, bool isSystemAdministrator, CancellationToken cancellationToken)
		{
			// prepare
			var contentType = await (requestInfo.GetObjectIdentity() ?? "").GetContentTypeByIDAsync(cancellationToken).ConfigureAwait(false) ?? throw new InformationNotFoundException();
			if (contentType.Organization == null || contentType.Module == null)
				throw new InformationInvalidException("The organization or module is invalid");

			// check permission
			var gotRights = isSystemAdministrator || requestInfo.Session.User.IsModerator(contentType.Module.WorkingPrivileges, null, contentType.Organization);
			if (!gotRights)
				throw new AccessDeniedException();

			// gathering formation
			var privileges = contentType.OriginalPrivileges?.Copy();
			var objectAlias = contentType.ObjectAlias;
			contentType.Update(requestInfo.BodyAsExpandoObject, "ID,SystemID,RepositoryID,ContentTypeDefinitionID,Privileges,Created,CreatedID,LastModified,LastModifiedID", _ =>
			{
				contentType.LastModified = DateTime.Now;
				contentType.LastModifiedID = requestInfo.Session.User.ID;
			});

			// validate
			contentType.Validate(requestInfo);

			// update
			var clearObjectsCache = !(contentType.OriginalPrivileges ?? new Privileges()).IsEquals(privileges);
			var response = await contentType.UpdateAsync(requestInfo, cancellationToken, clearObjectsCache, objectAlias).ConfigureAwait(false);

			// broadcast update when the privileges were changed
			// ...

			return response;
		}

		internal static async Task<JObject> DeleteContentTypeAsync(this RequestInfo requestInfo, bool isSystemAdministrator, CancellationToken cancellationToken)
		{
			// prepare
			var contentType = await (requestInfo.GetObjectIdentity() ?? "").GetContentTypeByIDAsync(cancellationToken).ConfigureAwait(false) ?? throw new InformationNotFoundException();
			if (contentType.Organization == null || contentType.Module == null)
				throw new InformationInvalidException("The organization or module is invalid");

			// check permission
			var gotRights = isSystemAdministrator || requestInfo.Session.User.IsAdministrator(contentType.Module.WorkingPrivileges, null, contentType.Organization);
			if (!gotRights)
				throw new AccessDeniedException();

			// delete
			return await contentType.DeleteAsync(requestInfo, true, true, true, cancellationToken).ConfigureAwait(false);
		}

		internal static async Task<JObject> DeleteAsync(this ContentType contentType, RequestInfo requestInfo, bool deleteContents, bool updateCache, bool sendUpdatingMessages, CancellationToken cancellationToken)
		{
			if (deleteContents)
				await (typeof(Link) == contentType.EntityDefinition?.Type
					? requestInfo.DeleteAsync<Link>(null, contentType.ID, updateCache, sendUpdatingMessages, cancellationToken)
					: typeof(Item) == contentType.EntityDefinition?.Type
						? requestInfo.DeleteAsync<Item>(null, contentType.ID, updateCache, sendUpdatingMessages, cancellationToken)
						: typeof(Content) == contentType.EntityDefinition?.Type
							? requestInfo.DeleteAsync<Content>(null, contentType.ID, updateCache, sendUpdatingMessages, cancellationToken)
							: typeof(Category) == contentType.EntityDefinition?.Type
								? requestInfo.DeleteAsync<Category>(null, contentType.ID, updateCache, sendUpdatingMessages, cancellationToken)
								: typeof(Form) == contentType.EntityDefinition?.Type
									? requestInfo.DeleteAsync<Form>(null, contentType.ID, updateCache, sendUpdatingMessages, cancellationToken)
									: Task.CompletedTask
				).ConfigureAwait(false);

			await ContentType.DeleteAsync(contentType.ID, requestInfo.Session.User.ID, cancellationToken).ConfigureAwait(false);

			if (updateCache)
				await Task.WhenAll
				(
					contentType.ClearCacheAsync(cancellationToken, requestInfo.CorrelationID, false, true, false, false),
					Utility.Cache.RemoveAsync(contentType.ObjectCacheKeys, cancellationToken)
				).ConfigureAwait(false);

			if (updateCache && contentType.Module?.ContentTypeIDs != null)
			{
				contentType.Module.ContentTypeIDs.Remove(contentType.ID);
				await contentType.Module.SetAsync(true, cancellationToken).ConfigureAwait(false);
				if (sendUpdatingMessages)
				{
					var objectName = contentType.Module.GetObjectName();
					var mjson = contentType.Module.ToJson();
					new UpdateMessage
					{
						Type = $"{requestInfo.ServiceName}#{objectName}#Update",
						Data = mjson,
						DeviceID = "*"
					}.Send();
					new CommunicateMessage(requestInfo.ServiceName)
					{
						Type = $"{objectName}#Update",
						Data = mjson,
						ExcludedNodeID = Utility.NodeID
					}.Send();
				}
			}

			var json = sendUpdatingMessages ? contentType.ToJson() : null;
			if (sendUpdatingMessages)
			{
				var objectName = contentType.GetObjectName();
				new UpdateMessage
				{
					Type = $"{requestInfo.ServiceName}#{objectName}#Delete",
					Data = json,
					DeviceID = "*"
				}.Send();
				new CommunicateMessage(requestInfo.ServiceName)
				{
					Type = $"{objectName}#Delete",
					Data = json,
					ExcludedNodeID = Utility.NodeID
				}.Send();
			}

			contentType.Remove()?.Module?.ContentTypeIDs?.Remove(contentType.ID);
			await contentType.SendNotificationAsync("Delete", contentType.Organization?.Notifications, ApprovalStatus.Published, ApprovalStatus.Published, requestInfo, cancellationToken).ConfigureAwait(false);
			return json;
		}

		static async Task DeleteAsync<T>(this RequestInfo requestInfo, string organizationID, string contentTypeID, bool updateCache, bool sendUpdatingMessages, CancellationToken cancellationToken) where T : class
		{
			var typeofT = typeof(T);
			IFilterBy<T> filter = typeofT == typeof(Link) || typeofT == typeof(Category)
				? string.IsNullOrWhiteSpace(organizationID)
					? Filters<T>.And(Filters<T>.Equals("RepositoryEntityID", contentTypeID), Filters<T>.IsNull("ParentID"))
					: Filters<T>.And(Filters<T>.Equals("SystemID", organizationID), Filters<T>.IsNull("ParentID"))
				: typeofT == typeof(Item) || typeofT == typeof(Content) || typeofT == typeof(Form)
					? string.IsNullOrWhiteSpace(organizationID)
						? Filters<T>.Equals("RepositoryEntityID", contentTypeID)
						: Filters<T>.Equals("SystemID", organizationID)
					: null;
			var objects = filter == null ? [] : await RepositoryMediator.FindAsync("", filter, null, 100, 1, null, false, null, 0, cancellationToken).ConfigureAwait(false) ?? [];
			while (objects.Count > 0)
			{
				await objects.Where(@object => @object != null).ToList().ForEachAsync(async @object =>
				{
					try
					{
						await (@object is Link link
							? link.DeleteAsync(requestInfo, true, updateCache, sendUpdatingMessages, cancellationToken)
							: @object is Category category
								? category.DeleteAsync(requestInfo, true, updateCache, sendUpdatingMessages, cancellationToken)
								: @object is Item item
									? item.DeleteAsync(requestInfo, updateCache, sendUpdatingMessages, cancellationToken)
									: @object is Content content
										? content.DeleteAsync(requestInfo, updateCache, sendUpdatingMessages, cancellationToken)
										: @object is Form form
											? form.DeleteAsync(requestInfo, updateCache, sendUpdatingMessages, cancellationToken)
											: Task.CompletedTask
						).ConfigureAwait(false);
					}
					catch (Exception ex)
					{
						await requestInfo.WriteErrorAsync(ex, $"Error occurred while deleting '{@object.GetAttributeValue("Title")}' [{@object.GetTypeName(true)} => {ex.Message}", "Trash").ConfigureAwait(false);
					}
				}, true, false).ConfigureAwait(false);
				objects = await RepositoryMediator.FindAsync("", filter, null, 100, 1, null, false, null, 0, cancellationToken).ConfigureAwait(false) ?? [];
			}
		}

		internal static async Task<JObject> SyncContentTypeAsync(this RequestInfo requestInfo, CancellationToken cancellationToken, bool sendNotifications = false, bool dontCreateNewVersion = false)
		{
			var @event = requestInfo.GetParameter("event") ?? requestInfo.GetParameter("x-original-event");
			if (string.IsNullOrWhiteSpace(@event) || !@event.IsEquals("Delete"))
				@event = "Update";

			var data = requestInfo.GetBodyExpando();
			var contentType = await data.Get<string>("ID").GetContentTypeByIDAsync(cancellationToken).ConfigureAwait(false);

			if (!@event.IsEquals("Delete"))
			{
				if (contentType == null)
				{
					contentType = ContentType.CreateInstance(data, obj => obj.Extras = data.Get<string>("Extras") ?? obj.Extras);
					await ContentType.CreateAsync(contentType, cancellationToken).ConfigureAwait(false);
				}
				else
					await ContentType.UpdateAsync(contentType.Update(data, null, obj => obj.Extras = data.Get<string>("Extras") ?? obj.Extras), dontCreateNewVersion, cancellationToken).ConfigureAwait(false);
			}
			else if (contentType != null)
				await ContentType.DeleteAsync(contentType.ID, contentType.LastModifiedID, cancellationToken).ConfigureAwait(false);

			// stop if has no info
			if (contentType == null)
				return new JObject();

			// clear related cache
			if (requestInfo.GetHeaderParameter("x-converter") == null || @event.IsEquals("Delete"))
				await contentType.ClearCacheAsync(cancellationToken, requestInfo.CorrelationID).ConfigureAwait(false);
			else
				await contentType.ClearRelatedCacheAsync(false, true, true, true, requestInfo.CorrelationID, cancellationToken).ConfigureAwait(false);

			// send notifications
			if (sendNotifications)
				await contentType.SendNotificationAsync(@event, contentType.Organization.Notifications, ApprovalStatus.Published, ApprovalStatus.Published, requestInfo, cancellationToken).ConfigureAwait(false);

			// send update messages
			var json = @event.IsEquals("Delete")
				? contentType.Remove().ToJson()
				: contentType.Set().ToJson();
			var objectName = contentType.GetObjectName();
			new UpdateMessage
			{
				Type = $"{requestInfo.ServiceName}#{objectName}#{@event}",
				Data = json,
				DeviceID = "*"
			}.Send();
			new CommunicateMessage(requestInfo.ServiceName)
			{
				Type = $"{objectName}#{@event}",
				Data = json,
				ExcludedNodeID = Utility.NodeID
			}.Send();
			return json;
		}

		internal static async Task<JObject> RollbackContentTypeAsync(this RequestInfo requestInfo, bool isSystemAdministrator, CancellationToken cancellationToken)
		{
			// prepare
			var contentType = await (requestInfo.GetObjectIdentity() ?? "").GetContentTypeByIDAsync(cancellationToken).ConfigureAwait(false);
			if (contentType == null)
				throw new InformationNotFoundException();
			else if (contentType.Organization == null || contentType.Module == null)
				throw new InformationInvalidException("The organization or module is invalid");

			// check permission
			var gotRights = isSystemAdministrator || requestInfo.Session.User.IsModerator(contentType.Module.WorkingPrivileges, null, contentType.Organization);
			if (!gotRights)
				throw new AccessDeniedException();

			// rollback
			contentType = await RepositoryMediator.RollbackAsync<ContentType>(requestInfo.GetParameter("x-version-id") ?? "", requestInfo.Session.User.ID, cancellationToken).ConfigureAwait(false);
			await Task.WhenAll
			(
				contentType.ClearCacheAsync(cancellationToken, requestInfo.CorrelationID, true, true, false, false),
				contentType.SendNotificationAsync("Rollback", contentType.Organization.Notifications, ApprovalStatus.Published, ApprovalStatus.Published, requestInfo, cancellationToken)
			).ConfigureAwait(false);

			// send update messages
			var versions = await contentType.FindVersionsAsync(cancellationToken, false).ConfigureAwait(false);
			var response = contentType.Set(true).ToJson();
			var objectName = contentType.GetObjectName();
			new UpdateMessage
			{
				Type = $"{requestInfo.ServiceName}#{objectName}#Update",
				Data = response.UpdateVersions(versions),
				DeviceID = "*"
			}.Send();
			new CommunicateMessage(requestInfo.ServiceName)
			{
				Type = $"{objectName}#Update",
				Data = response,
				ExcludedNodeID = Utility.NodeID
			}.Send();
			return response;
		}
	}
}