#region Related components
using System;
using System.Dynamic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Serialization;
using System.Collections.Generic;
using MsgPack.Serialization;
using MongoDB.Bson.Serialization.Attributes;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using net.vieapps.Components.Utility;
using net.vieapps.Components.Security;
using net.vieapps.Components.Repository;
using net.vieapps.Services.MCP;
#endregion

namespace net.vieapps.Services.Portals
{
	[BsonIgnoreExtraElements, DebuggerDisplay("ID = {ID}, Title = {Title}")]
	[Entity(CollectionName = "CMS_Contents", TableName = "T_Portals_CMS_Contents", CacheClass = typeof(Utility), CacheName = "Cache", Searchable = true, ID = "B0000000000000000000000000000002", Title = "Content", Description = "Complex content in CMS module (article/news)", ObjectNamePrefix = "CMS.", MultipleIntances = true, Indexable = true, Extendable = true)]
	public sealed class Content : Repository<Content>, IBusinessObject, IAliasEntity
	{
		public Content() : base()
			=> this.Created = this.LastModified = DateTime.Now;

		[JsonConverter(typeof(StringEnumConverter)), BsonRepresentation(MongoDB.Bson.BsonType.String)]
		[Sortable(IndexName = "Management")]
		[FormControl(Segment = "management", Label = "{{portals.cms.contents.controls.[name].label}}", PlaceHolder = "{{portals.cms.contents.controls.[name].placeholder}}", Description = "{{portals.cms.contents.controls.[name].description}}")]
		[McpResourceJsonSchema(EnumValues = "Draft;Pending;Rejected;Approved;Published;Archived")]
		public ApprovalStatus Status { get; set; } = ApprovalStatus.Pending;

		[Property(MaxLength = 32, NotNull = true, NotEmpty = true)]
		[Sortable(IndexName = "Management")]
		[ParentMapping(Type = typeof(Category))]
		[FormControl(Segment = "management", ControlType = "Lookup", Multiple = false, LookupObjectIsNested = true, Label = "{{portals.cms.contents.controls.[name].label}}", PlaceHolder = "{{portals.cms.contents.controls.[name].placeholder}}", Description = "{{portals.cms.contents.controls.[name].description}}")]
		public string CategoryID { get; set; }

		[XmlIgnore]
		[MultipleParentMappings(TableName = "T_Portals_CMS_Contents_Categories", LinkColumn = "ContentID", MapColumn = "CategoryID")]
		[FormControl(Segment = "management", ControlType = "Lookup", Multiple = true, LookupObjectIsNested = true, Label = "{{portals.cms.contents.controls.[name].label}}", PlaceHolder = "{{portals.cms.contents.controls.[name].placeholder}}", Description = "{{portals.cms.contents.controls.[name].description}}")]
		public List<string> OtherCategories { get; set; }

		[Property(MaxLength = 250, NotNull = true, NotEmpty = true)]
		[Alias(Properties = "CategoryID"), Searchable]
		[FormControl(Segment = "management", Label = "{{portals.cms.contents.controls.[name].label}}", PlaceHolder = "{{portals.cms.contents.controls.[name].placeholder}}", Description = "{{portals.cms.contents.controls.[name].description}}")]
		public string Alias { get; set; }

		[Property(MaxLength = 10)]
		[Sortable(IndexName = "Times")]
		[FormControl(Segment = "management", ControlType = "DatePicker", DatePickerWithTimes = false, DataType = "date", Label = "{{portals.cms.contents.controls.[name].label}}", PlaceHolder = "{{portals.cms.contents.controls.[name].placeholder}}", Description = "{{portals.cms.contents.controls.[name].description}}")]
		public string StartDate { get; set; } = DateTime.Now.ToDTString(false, false);

		[Property(MaxLength = 10)]
		[Sortable(IndexName = "Times")]
		[FormControl(Segment = "management", ControlType = "DatePicker", DatePickerWithTimes = false, Label = "{{portals.cms.contents.controls.[name].label}}", PlaceHolder = "{{portals.cms.contents.controls.[name].placeholder}}", Description = "{{portals.cms.contents.controls.[name].description}}")]
		public string EndDate { get; set; }

		[Sortable(IndexName = "Times")]
		[FormControl(Segment = "management", ControlType = "DatePicker", DatePickerWithTimes = true, Label = "{{portals.cms.contents.controls.[name].label}}", PlaceHolder = "{{portals.cms.contents.controls.[name].placeholder}}", Description = "{{portals.cms.contents.controls.[name].description}}")]
		public DateTime? PublishedTime { get; set; }

		[Property(MaxLength = 250)]
		[Sortable(IndexName = "Tags"), Searchable]
		[FormControl(Segment = "management", Label = "{{portals.cms.contents.controls.[name].label}}", PlaceHolder = "{{portals.cms.contents.controls.[name].placeholder}}", Description = "{{portals.cms.contents.controls.[name].description}}")]
		public string Tags { get; set; }

		[Sortable(IndexName = "Management")]
		[FormControl(Segment = "management", Label = "{{portals.cms.contents.controls.[name].label}}", PlaceHolder = "{{portals.cms.contents.controls.[name].placeholder}}", Description = "{{portals.cms.contents.controls.[name].description}}")]
		public bool AllowComments { get; set; } = false;

		[FormControl(Segment = "management", Label = "{{portals.cms.contents.controls.[name].label}}", PlaceHolder = "{{portals.cms.contents.controls.[name].placeholder}}", Description = "{{portals.cms.contents.controls.[name].description}}")]
		public string InlineScripts { get; set; }

		[Property(MaxLength = 250, NotNull = true, NotEmpty = true)]
		[Sortable(IndexName = "Title"), Searchable]
		[FormControl(Segment = "basic", Label = "{{portals.cms.contents.controls.[name].label}}", PlaceHolder = "{{portals.cms.contents.controls.[name].placeholder}}", Description = "{{portals.cms.contents.controls.[name].description}}")]
		public override string Title { get; set; }

		[Property(MaxLength = 250)]
		[Sortable(IndexName = "Title"), Searchable]
		[FormControl(Segment = "basic", Label = "{{portals.cms.contents.controls.[name].label}}", PlaceHolder = "{{portals.cms.contents.controls.[name].placeholder}}", Description = "{{portals.cms.contents.controls.[name].description}}")]
		public string SubTitle { get; set; }

		[Property(MaxLength = 250)]
		[Sortable(IndexName = "Author"), Searchable]
		[FormControl(Segment = "basic", Label = "{{portals.cms.contents.controls.[name].label}}", PlaceHolder = "{{portals.cms.contents.controls.[name].placeholder}}", Description = "{{portals.cms.contents.controls.[name].description}}")]
		public string Author { get; set; }

		[Property(MaxLength = 250)]
		[Sortable(IndexName = "Author"), Searchable]
		[FormControl(Segment = "basic", Label = "{{portals.cms.contents.controls.[name].label}}", PlaceHolder = "{{portals.cms.contents.controls.[name].placeholder}}", Description = "{{portals.cms.contents.controls.[name].description}}")]
		public string AuthorTitle { get; set; }

		[Property(MaxLength = 250)]
		[Sortable(IndexName = "Source"), Searchable]
		[FormControl(Segment = "basic", Label = "{{portals.cms.contents.controls.[name].label}}", PlaceHolder = "{{portals.cms.contents.controls.[name].placeholder}}", Description = "{{portals.cms.contents.controls.[name].description}}")]
		public string Source { get; set; }

		[Property(MaxLength = 1000)]
		[FormControl(Segment = "basic", DataType = "url", Label = "{{portals.cms.contents.controls.[name].label}}", PlaceHolder = "{{portals.cms.contents.controls.[name].placeholder}}", Description = "{{portals.cms.contents.controls.[name].description}}")]
		public string SourceURL { get; set; }

		[Property(MaxLength = 1000)]
		[Searchable]
		[FormControl(Segment = "basic", ControlType = "TextArea", Label = "{{portals.cms.contents.controls.[name].label}}", PlaceHolder = "{{portals.cms.contents.controls.[name].placeholder}}", Description = "{{portals.cms.contents.controls.[name].description}}")]
		public string Summary { get; set; }

		[Searchable]
		[Property(IsCLOB = true)]
		[FormControl(Segment = "basic", ControlType = "TextEditor", Label = "{{portals.cms.contents.controls.[name].label}}", PlaceHolder = "{{portals.cms.contents.controls.[name].placeholder}}", Description = "{{portals.cms.contents.controls.[name].description}}")]
		public string Details { get; set; }

		[XmlIgnore]
		[ChildrenMappings(TableName = "T_Portals_CMS_Contents_Relateds", LinkColumn = "FromID", MapColumn = "ToID", Type = typeof(Content))]
		[FormControl(Segment = "related", ControlType = "Lookup", Multiple = true, Label = "{{portals.cms.contents.controls.[name].label}}", PlaceHolder = "{{portals.cms.contents.controls.[name].placeholder}}", Description = "{{portals.cms.contents.controls.[name].description}}")]
		public List<string> Relateds { get; set; }

		[XmlIgnore]
		[AsJson]
		[FormControl(Segment = "related", AsArray = true, Label = "{{portals.cms.contents.controls.[name].label}}", PlaceHolder = "{{portals.cms.contents.controls.[name].placeholder}}", Description = "{{portals.cms.contents.controls.[name].description}}")]
		public List<ExternalRelated> ExternalRelateds { get; set; }

		[Sortable(IndexName = "Audits")]
		[FormControl(Hidden = true), McpResourceJsonSchema(Title = "Creation time", Description = "Creation time of the content", IgnoreInput = true, IgnoreSearch = true)]
		public DateTime Created { get; set; }

		[Sortable(IndexName = "Audits")]
		[FormControl(Hidden = true), McpResourceJsonSchema(Title = "Creator", Description = "Identity that create the content", IgnoreInput = true, IgnoreSearch = true)]
		public string CreatedID { get; set; }

		[Sortable(IndexName = "Audits")]
		[FormControl(Hidden = true), McpResourceJsonSchema(Title = "Last modification", Description = "Last modification time of the content", IgnoreInput = true, IgnoreSearch = true)]
		public DateTime LastModified { get; set; }

		[Sortable(IndexName = "Audits")]
		[FormControl(Hidden = true), McpResourceJsonSchema(Title = "Modifier", Description = "Identity that last modified the content", IgnoreInput = true, IgnoreSearch = true)]
		public string LastModifiedID { get; set; }

		[Property(MaxLength = 32, NotNull = true, NotEmpty = true)]
		[Sortable(IndexName = "Management")]
		[FormControl(Hidden = true), McpResourceJsonSchema(Title = "System identifier", Description = "Identity of the system (means organization) that content is belong to")]
		public override string SystemID { get; set; }

		[Property(MaxLength = 32, NotNull = true, NotEmpty = true)]
		[Sortable(IndexName = "Management")]
		[FormControl(Hidden = true), McpResourceJsonSchema(Title = "Repository identifier", Description = "Identity of the repository (means business module) that content is belong to")]
		public override string RepositoryID { get; set; }

		[Property(MaxLength = 32, NotNull = true, NotEmpty = true)]
		[Sortable(IndexName = "Management")]
		[FormControl(Hidden = true), McpResourceJsonSchema(Title = "Entity identifier", Description = "Identity of the repository entity (means business content-type) that content is belong to")]
		public override string RepositoryEntityID { get; set; }

		[Ignore, JsonIgnore, BsonIgnore, XmlIgnore, MessagePackIgnore]
		public string OrganizationID => this.SystemID;

		[Ignore, JsonIgnore, BsonIgnore, XmlIgnore, MessagePackIgnore]
		public Organization Organization => (this.OrganizationID ?? "").GetOrganizationByID();

		[Ignore, JsonIgnore, BsonIgnore, XmlIgnore, MessagePackIgnore]
		IPortalObject IBusinessObject.Organization => this.Organization;

		[Ignore, JsonIgnore, BsonIgnore, XmlIgnore, MessagePackIgnore]
		public string ModuleID => this.RepositoryID;

		[Ignore, JsonIgnore, BsonIgnore, XmlIgnore, MessagePackIgnore]
		public Module Module => (this.ModuleID ?? "").GetModuleByID();

		[Ignore, JsonIgnore, BsonIgnore, XmlIgnore, MessagePackIgnore]
		IPortalModule IBusinessObject.Module => this.Module;

		[Ignore, JsonIgnore, BsonIgnore, XmlIgnore, MessagePackIgnore]
		public string ContentTypeID => this.RepositoryEntityID;

		[Ignore, JsonIgnore, BsonIgnore, XmlIgnore, MessagePackIgnore]
		public ContentType ContentType => (this.ContentTypeID ?? "").GetContentTypeByID();

		[Ignore, JsonIgnore, BsonIgnore, XmlIgnore, MessagePackIgnore]
		IPortalContentType IBusinessObject.ContentType => this.ContentType;

		[Ignore, JsonIgnore, BsonIgnore, XmlIgnore, MessagePackIgnore]
		public Category Category => (this.CategoryID ?? "").GetCategoryByID();

		[Ignore, JsonIgnore, BsonIgnore, XmlIgnore, MessagePackIgnore]
		public override RepositoryBase Parent => this.Category;

		[Ignore, JsonIgnore, BsonIgnore, XmlIgnore, MessagePackIgnore]
		IBusinessEntity IBusinessEntity.Parent => this.Category;

		[Ignore, JsonIgnore, BsonIgnore, XmlIgnore, MessagePackIgnore]
		IPortalObject IPortalObject.Parent => this.Category;

		[Ignore, JsonIgnore, BsonIgnore, XmlIgnore, MessagePackIgnore]
		public Desktop Desktop => this.Category?.Desktop ?? this.ContentType?.Desktop;

		[Ignore, JsonIgnore, XmlIgnore, BsonIgnore, MessagePackIgnore]
		public override Privileges WorkingPrivileges => this._workingPrivileges ?? (this._workingPrivileges = (this.OriginalPrivileges ?? new()).Combine((this.Category?.WorkingPrivileges ?? new()).Combine(this.ContentType?.WorkingPrivileges)));

		public override string GetObjectName(bool includePrefixAndSuffix)
			=> this.GetObjectName(this.ContentType, includePrefixAndSuffix);

		public string GetURL(string desktop = null, bool addPageNumberHolder = false, string parentIdentity = null)
			=> $"~/{this.Category?.Desktop?.Alias ?? this.ContentType?.Desktop?.Alias ?? desktop ?? "-default"}/{this.Category?.Alias ?? parentIdentity ?? "-"}/{this.Alias}{(addPageNumberHolder ? "/{{pageNumber}}" : "")}{(this.Organization != null && this.Organization.AlwaysUseHtmlSuffix ? ".html" : "")}".ToLower();

		public string GetURL(bool addPageNumberHolder)
			=> this.GetURL(null, addPageNumberHolder, null);

		public IAliasEntity GetByAlias(string repositoryEntityID, string alias, string parentIdentity = null)
			=> Content.GetContentByAlias(repositoryEntityID, alias, parentIdentity);

		public async Task<IAliasEntity> GetByAliasAsync(string repositoryEntityID, string alias, string parentIdentity = null, CancellationToken cancellationToken = default)
			=> await Content.GetContentByAliasAsync(repositoryEntityID, alias, parentIdentity, cancellationToken).ConfigureAwait(false);

		internal static Content GetContentByAlias(ContentType contentType, string alias, string parentIdentity)
		{
			if (contentType == null || string.IsNullOrWhiteSpace(alias) || string.IsNullOrWhiteSpace(parentIdentity))
				return null;

			var category = parentIdentity.IsValidUUID()
				? parentIdentity.GetCategoryByID()
				: (contentType.GetParent()?.RepositoryEntityID ?? "").GetCategoryByAlias(parentIdentity.NormalizeAlias());

			if (category == null)
				return null;

			var aliasKey = category.ID.GetContentAliasKey(contentType.ID, alias);
			if (Utility.NotRecognizedAliases.Contains(aliasKey))
				return null;

			var cacheKey = contentType.GetCacheKeyOfAlias(category, alias);
			var contentID = Utility.IsCacheAvailable() ? Utility.Cache.Get<string>(cacheKey) : null;

			var content = !string.IsNullOrWhiteSpace(contentID) && contentID.IsValidUUID()
				? Content.Get(contentID, Utility.IsCacheAvailable())
				: Content.Get(contentType.GetContentByAliasFilter(category, alias), null, contentType.ID);

			if (content != null)
				Task.WhenAll
				(
					Utility.Cache.SetAsync(cacheKey, content.ID, Utility.CancellationToken),
					Utility.Cache.AddSetMemberAsync(contentType.GetSetCacheKey(), cacheKey, Utility.CancellationToken)
				).Execute();
			else
				Utility.NotRecognizedAliases.Add(aliasKey);

			return content;
		}

		internal static async Task<Content> GetContentByAliasAsync(ContentType contentType, string alias, string parentIdentity, CancellationToken cancellationToken = default)
		{
			if (contentType == null || string.IsNullOrWhiteSpace(alias) || string.IsNullOrWhiteSpace(parentIdentity))
				return null;

			var category = parentIdentity.IsValidUUID()
				? await parentIdentity.GetCategoryByIDAsync(cancellationToken).ConfigureAwait(false)
				: await (contentType.GetParent()?.RepositoryEntityID ?? "").GetCategoryByAliasAsync(parentIdentity.NormalizeAlias(), cancellationToken).ConfigureAwait(false);

			if (category == null)
				return null;

			var aliasKey = category.ID.GetContentAliasKey(contentType.ID, alias);
			if (Utility.NotRecognizedAliases.Contains(aliasKey))
				return null;

			var cacheKey = contentType.GetCacheKeyOfAlias(category, alias);
			var contentID = Utility.IsCacheAvailable() ? await Utility.Cache.GetAsync<string>(cacheKey, cancellationToken).ConfigureAwait(false) : null;

			var content = !string.IsNullOrWhiteSpace(contentID) && contentID.IsValidUUID()
				? await Content.GetAsync(contentID, Utility.IsCacheAvailable(), cancellationToken).ConfigureAwait(false)
				: await Content.GetAsync(contentType.GetContentByAliasFilter(category, alias), null, contentType.ID, cancellationToken).ConfigureAwait(false);

			if (content != null)
				Task.WhenAll
				(
					Utility.Cache.SetAsync(cacheKey, content.ID, Utility.CancellationToken),
					Utility.Cache.AddSetMemberAsync(contentType.GetSetCacheKey(), cacheKey, Utility.CancellationToken)
				).Execute();
			else
				Utility.NotRecognizedAliases.Add(aliasKey);

			return content;
		}

		internal static Content GetContentByAlias(string repositoryEntityID, string alias, string parentIdentity)
			=> string.IsNullOrWhiteSpace(repositoryEntityID) || string.IsNullOrWhiteSpace(alias) || string.IsNullOrWhiteSpace(parentIdentity)
				? null
				: Content.GetContentByAlias(repositoryEntityID.GetContentTypeByID(), alias, parentIdentity);

		internal static async Task<Content> GetContentByAliasAsync(string repositoryEntityID, string alias, string parentIdentity, CancellationToken cancellationToken = default)
			=> string.IsNullOrWhiteSpace(repositoryEntityID) || string.IsNullOrWhiteSpace(alias) || string.IsNullOrWhiteSpace(parentIdentity)
				? null
				: await Content.GetContentByAliasAsync(await repositoryEntityID.GetContentTypeByIDAsync(cancellationToken).ConfigureAwait(false), alias, parentIdentity, cancellationToken).ConfigureAwait(false);

		internal Content ReUpdate(ExpandoObject data = null)
		{
			this._workingPrivileges = null;
			if (data != null)
				this.Update(data, null, out var _);
			return this;
		}

	}

	public sealed class ExternalRelated
	{
		public ExternalRelated() { }

		[FormControl(MaxLength = 250)]
		public string Title { get; set; }

		[FormControl(ControlType = "TextArea", MaxLength = 4000)]
		public string Summary { get; set; }

		[FormControl(DataType = "url", MaxLength = 1000)]
		public string URL { get; set; }
	}
}